namespace Lispish;

// A port of Parinfer 3.13.1 (https://github.com/parinfer/parinfer.js), which is
//
//   Copyright 2015-2017 © Shaun Lebron
//   MIT License
//
// The names of the functions and of what they keep are the library's, so that the two can be read side by side.
// What is not in the library: a block comment, #| |#, whose characters are not code, and the brackets that are
// Lispish's, which are the defaults of the options below. The library's own cases are run against this
// (tests/Lispish.Tests/Fixtures/parinfer/), with the brackets that they were written with.

/// <summary>What Parinfer is asked to do, besides the text.</summary>
public sealed record ParinferOptions
{
    public int? CursorX { get; init; }
    public int? CursorLine { get; init; }
    public int? PrevCursorX { get; init; }
    public int? PrevCursorLine { get; init; }
    public int? SelectionStartLine { get; init; }
    public IReadOnlyList<ParinferChange>? Changes { get; init; }
    public bool ForceBalance { get; init; }
    public bool PartialResult { get; init; }
    public string CommentChars { get; init; } = ";";
    public string OpenParenChars { get; init; } = BracketPairs.Openers;
    public string CloseParenChars { get; init; } = BracketPairs.Closers;

    /// <summary>Whether #| and |# start and end a comment that may go over lines.</summary>
    public bool BlockComments { get; init; } = true;
}

/// <summary>An edit that was made, with the position in the new text that it starts at.</summary>
public sealed record ParinferChange(int LineNo, int X, string OldText, string NewText);

public sealed record ParinferError(string Name, string Message, int LineNo, int X);

public sealed record ParinferTabStop(char Ch, int X, int LineNo, int? ArgX);

public sealed record ParinferParenTrail(int LineNo, int StartX, int EndX);

public sealed record ParinferResult(
    string Text, int? CursorX, int? CursorLine, bool Success, ParinferError? Error,
    IReadOnlyList<ParinferTabStop> TabStops, IReadOnlyList<ParinferParenTrail>? ParenTrails);

internal sealed class ParinferEngine
{
    private const int Null = -999;
    private const string Indent = "INDENT";
    private const string Paren = "PAREN";

    private const string ErrorQuoteDanger = "quote-danger";
    private const string ErrorEolBackslash = "eol-backslash";
    private const string ErrorUnclosedQuote = "unclosed-quote";
    private const string ErrorUnclosedParen = "unclosed-paren";
    private const string ErrorUnmatchedCloseParen = "unmatched-close-paren";
    private const string ErrorUnmatchedOpenParen = "unmatched-open-paren";
    private const string ErrorLeadingCloseParen = "leading-close-paren";

    private static readonly Dictionary<string, string> ErrorMessages = new()
    {
        [ErrorQuoteDanger] = "Quotes must balanced inside comment blocks.",
        [ErrorEolBackslash] = "Line cannot end in a hanging backslash.",
        [ErrorUnclosedQuote] = "String is missing a closing quote.",
        [ErrorUnclosedParen] = "Unclosed open-paren.",
        [ErrorUnmatchedCloseParen] = "Unmatched close-paren.",
        [ErrorUnmatchedOpenParen] = "Unmatched open-paren.",
        [ErrorLeadingCloseParen] = "Line cannot lead with a close-paren.",
    };

    private sealed class Opener
    {
        public int InputLineNo, InputX, LineNo, X, IndentDelta, MaxChildIndent = Null, ArgX = Null;
        public char Ch;
    }

    private sealed class Clamped
    {
        public int StartX = Null, EndX = Null;
        public List<Opener> Openers = [];
    }

    private sealed class ParenTrail
    {
        public int LineNo = Null, StartX = Null, EndX = Null;
        public List<Opener> Openers = [];
        public Clamped Clamped = new();
    }

    private sealed class ErrorPos
    {
        public int LineNo, X, InputLineNo, InputX;
    }

    private sealed class ParinferException(ParinferError error) : Exception(error.Message)
    {
        public ParinferError Error { get; } = error;
    }

    private sealed class ExitToParenMode : Exception;

    private sealed record Change(int X, int LineNo, string OldText, string NewText, int OldEndX, int NewEndX, int NewEndLineNo);

    // ---- the running result ----

    private readonly string _text;
    private readonly ParinferOptions _options;
    private string _mode;
    private readonly bool _smart;

    private readonly int _origCursorX = Null, _origCursorLine = Null;
    private readonly string[] _inputLines;
    private readonly bool[][] _block; // for each input character, whether a block comment has it
    private readonly bool[][] _inName; // the brackets of array types
    private readonly bool[] _opensInBlock; // for each input line, whether it starts inside a block comment
    private int _inputLineNo = -1, _inputX = -1;
    private readonly List<string> _lines = [];
    private int _lineNo = -1;
    private string _ch = "";
    private int _x, _indentX = Null;
    private readonly List<Opener> _parenStack = [];
    private readonly List<ParinferTabStop> _tabStops = [];
    private readonly List<(int Line, int StartX, int EndX)> _parenTrails = [];
    private ParenTrail _parenTrail = new();
    private int _cursorX = Null, _cursorLine = Null, _prevCursorX = Null, _prevCursorLine = Null, _selectionStartLine = Null;
    private readonly Dictionary<int, Dictionary<int, Change>>? _changes;
    private bool _isInCode = true, _isEscaping, _isEscaped, _isInStr, _isInComment, _quoteDanger, _trackingIndent, _skipChar, _success;
    private int _commentX = Null;
    private int _maxIndent = Null, _indentDelta;
    private string? _trackingArgTabStop;
    private readonly Dictionary<string, ErrorPos> _errorPosCache = [];
    private bool _startsInBlock;

    private ParinferEngine(string text, ParinferOptions options, string mode, bool smart)
    {
        (_text, _options, _mode, _smart) = (text, options, mode, smart);
        _inputLines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
        (_block, _inName, _opensInBlock) = Blocks(_inputLines, options);
        if (options.CursorX is { } cx) (_cursorX, _origCursorX) = (cx, cx);
        if (options.CursorLine is { } cl) (_cursorLine, _origCursorLine) = (cl, cl);
        if (options.PrevCursorX is { } px) _prevCursorX = px;
        if (options.PrevCursorLine is { } pl) _prevCursorLine = pl;
        if (options.SelectionStartLine is { } sl) _selectionStartLine = sl;
        if (options.Changes is { } changes) _changes = TransformChanges(changes);
    }

    // ---- block comments, whose characters are not code, and the [] of array types, which are part of a name ----

    private static (bool[][] Mask, bool[][] Names, bool[] StartsInside) Blocks(string[] lines, ParinferOptions options)
    {
        var mask = lines.Select(l => new bool[l.Length]).ToArray();
        var names = lines.Select(l => new bool[l.Length]).ToArray();
        var starts = new bool[lines.Length];
        if (!options.BlockComments) return (mask, names, starts);
        var (depth, inString, escaping) = (0, false, false);
        for (var li = 0; li < lines.Length; li++)
        {
            var line = lines[li];
            starts[li] = depth > 0;
            if (li == 0 && Scanning.StartsShebang(line, 0))
            {
                Array.Fill(mask[0], true);
                continue;
            }

            for (var x = 0; x < line.Length; x++)
            {
                var c = line[x];
                if (depth > 0)
                {
                    mask[li][x] = true;
                    if (c == '|' && x + 1 < line.Length && line[x + 1] == '#') { mask[li][++x] = true; depth--; }
                    else if (c == '#' && x + 1 < line.Length && line[x + 1] == '|') { mask[li][++x] = true; depth++; }
                    continue;
                }

                if (escaping) { escaping = false; continue; }
                if (inString)
                {
                    if (c == '\\') escaping = true;
                    else if (c == '"') inString = false;
                    continue;
                }

                if (c == '\\') escaping = true;
                else if (c == '"') inString = true;
                else if (options.CommentChars.Contains(c)) break;
                else if (c == '[' && x > 0 && Parser.ArraySuffix(line.AsSpan(x)) is var suffix and > 0
                    && (names[li][x - 1] || !char.IsWhiteSpace(line[x - 1]) && !Scanning.Delimiters.Contains(line[x - 1])))
                {
                    Array.Fill(names[li], true, x, suffix);
                    x += suffix - 1;
                }
                else if (c == '#' && x + 1 < line.Length && line[x + 1] == '|')
                {
                    mask[li][x] = mask[li][x + 1] = true;
                    x++;
                    depth = 1;
                }
            }

            escaping = false; // a backslash that ends a line escapes nothing here
        }

        return (mask, names, starts);
    }

    // ---- options ----

    private static Dictionary<int, Dictionary<int, Change>> TransformChanges(IReadOnlyList<ParinferChange> changes)
    {
        var lines = new Dictionary<int, Dictionary<int, Change>>();
        foreach (var raw in changes)
        {
            var newLines = raw.NewText.Split(["\r\n", "\n"], StringSplitOptions.None);
            var oldLines = raw.OldText.Split(["\r\n", "\n"], StringSplitOptions.None);
            var oldEndX = (oldLines.Length == 1 ? raw.X : 0) + oldLines[^1].Length;
            var newEndX = (newLines.Length == 1 ? raw.X : 0) + newLines[^1].Length;
            var newEndLineNo = raw.LineNo + newLines.Length - 1;
            var change = new Change(raw.X, raw.LineNo, raw.OldText, raw.NewText, oldEndX, newEndX, newEndLineNo);
            if (!lines.TryGetValue(newEndLineNo, out var line)) lines[newEndLineNo] = line = [];
            line[newEndX] = change;
        }

        return lines;
    }

    // ---- errors ----

    private ErrorPos CacheErrorPos(string name) =>
        _errorPosCache[name] = new ErrorPos { LineNo = _lineNo, X = _x, InputLineNo = _inputLineNo, InputX = _inputX };

    private ParinferException CreateError(string name)
    {
        _errorPosCache.TryGetValue(name, out var cache);
        var partial = _options.PartialResult;
        var (lineNo, x) = cache is not null
            ? (partial ? cache.LineNo : cache.InputLineNo, partial ? cache.X : cache.InputX)
            : (partial ? _lineNo : _inputLineNo, partial ? _x : _inputX);
        if (name == ErrorUnclosedParen && Peek(_parenStack, 0) is { } opener)
            (lineNo, x) = partial ? (opener.LineNo, opener.X) : (opener.InputLineNo, opener.InputX);
        return new ParinferException(new ParinferError(name, ErrorMessages[name], lineNo, x));
    }

    private static T? Peek<T>(List<T> list, int fromBack) where T : class =>
        fromBack >= list.Count ? null : list[list.Count - 1 - fromBack];

    // ---- line operations ----

    private bool IsCursorAffected(int start, int end) =>
        _cursorX == start && _cursorX == end ? _cursorX == 0 : _cursorX >= end;

    private void ShiftCursorOnEdit(int lineNo, int start, int end, string replace)
    {
        var dx = replace.Length - (end - start);
        if (dx != 0 && _cursorLine == lineNo && _cursorX != Null && IsCursorAffected(start, end)) _cursorX += dx;
    }

    private void ReplaceWithinLine(int lineNo, int startIdx, int endIdx, string replace)
    {
        var line = _lines[lineNo];
        _lines[lineNo] = line[..Math.Min(startIdx, line.Length)] + replace + (endIdx >= line.Length ? "" : line[endIdx..]);
        ShiftCursorOnEdit(lineNo, startIdx, endIdx, replace);
    }

    private void InsertWithinLine(int lineNo, int idx, string insert) => ReplaceWithinLine(lineNo, idx, idx, insert);

    private void InitLine()
    {
        _x = 0;
        _lineNo++;
        _indentX = Null;
        _commentX = Null;
        _indentDelta = 0;
        _errorPosCache.Remove(ErrorUnmatchedCloseParen);
        _errorPosCache.Remove(ErrorUnmatchedOpenParen);
        _errorPosCache.Remove(ErrorLeadingCloseParen);
        _trackingArgTabStop = null;
        _trackingIndent = !_isInStr && !_startsInBlock;
    }

    // if the current character has changed, commit its change to the current line.
    private void CommitChar(string origCh)
    {
        if (origCh != _ch)
        {
            ReplaceWithinLine(_lineNo, _x, _x + origCh.Length, _ch);
            _indentDelta = _indentDelta - origCh.Length - _ch.Length;
        }

        _x += _ch.Length;
    }

    private static int Clamp(int val, int min, int max)
    {
        if (min != Null) val = Math.Max(min, val);
        if (max != Null) val = Math.Min(max, val);
        return val;
    }

    // ---- questions about characters ----

    private bool IsOpenParen(string ch) => ch.Length == 1 && _options.OpenParenChars.Contains(ch[0]);
    private bool IsCloseParen(string ch) => ch.Length == 1 && _options.CloseParenChars.Contains(ch[0]);
    private bool IsCommentChar(string ch) => ch.Length == 1 && _options.CommentChars.Contains(ch[0]);

    // The bracket that a closing one matches. The two lists are in the same order.
    private char Match(char ch)
    {
        var close = _options.CloseParenChars.IndexOf(ch);
        return close >= 0 ? _options.OpenParenChars[close] : _options.CloseParenChars[_options.OpenParenChars.IndexOf(ch)];
    }

    private bool IsValidCloseParen(string ch) => _parenStack.Count > 0 && Peek(_parenStack, 0)!.Ch == Match(ch[0]);

    private bool IsWhitespace() => !_isEscaped && _ch is " " or "  ";

    private bool IsClosable()
    {
        var isCloser = IsCloseParen(_ch) && !_isEscaped;
        return _isInCode && !IsWhitespace() && _ch != "" && !isCloser;
    }

    // ---- advanced operations on characters ----

    private bool CheckCursorHolding()
    {
        var opener = Peek(_parenStack, 0)!;
        var parent = Peek(_parenStack, 1);
        var holdMinX = parent is null ? 0 : parent.X + 1;
        var holdMaxX = opener.X;

        var holding = _cursorLine == opener.LineNo && holdMinX <= _cursorX && _cursorX <= holdMaxX;
        if (_changes is null && _prevCursorLine != Null)
        {
            var prevHolding = _prevCursorLine == opener.LineNo && holdMinX <= _prevCursorX && _prevCursorX <= holdMaxX;
            if (prevHolding && !holding) throw new ExitToParenMode();
        }

        return holding;
    }

    private void TrackArgTabStop(string state)
    {
        if (state == "space")
        {
            if (_isInCode && IsWhitespace()) _trackingArgTabStop = "arg";
        }
        else if (state == "arg" && !IsWhitespace())
        {
            Peek(_parenStack, 0)!.ArgX = _x;
            _trackingArgTabStop = null;
        }
    }

    // ---- literal character events ----

    private void OnOpenParen()
    {
        if (!_isInCode) return;
        _parenStack.Add(new Opener
        {
            InputLineNo = _inputLineNo, InputX = _inputX, LineNo = _lineNo, X = _x, Ch = _ch[0], IndentDelta = _indentDelta,
        });
        _trackingArgTabStop = "space";
    }

    private void OnMatchedCloseParen()
    {
        var opener = Peek(_parenStack, 0)!;
        _parenTrail.EndX = _x + 1;
        _parenTrail.Openers.Add(opener);

        if (_mode == Indent && _smart && CheckCursorHolding())
        {
            var (origStartX, origEndX, origOpeners) = (_parenTrail.StartX, _parenTrail.EndX, _parenTrail.Openers);
            ResetParenTrail(_lineNo, _x + 1);
            _parenTrail.Clamped.StartX = origStartX;
            _parenTrail.Clamped.EndX = origEndX;
            _parenTrail.Clamped.Openers = origOpeners;
        }

        _parenStack.RemoveAt(_parenStack.Count - 1);
        _trackingArgTabStop = null;
    }

    private void OnUnmatchedCloseParen()
    {
        if (_mode == Paren)
        {
            var trail = _parenTrail;
            var inLeadingParenTrail = trail.LineNo == _lineNo && trail.StartX == _indentX;
            var canRemove = _smart && inLeadingParenTrail;
            if (!canRemove) throw CreateError(ErrorUnmatchedCloseParen);
        }
        else if (_mode == Indent && !_errorPosCache.ContainsKey(ErrorUnmatchedCloseParen))
        {
            CacheErrorPos(ErrorUnmatchedCloseParen);
            if (Peek(_parenStack, 0) is { } opener)
            {
                var e = CacheErrorPos(ErrorUnmatchedOpenParen);
                e.InputLineNo = opener.InputLineNo;
                e.InputX = opener.InputX;
            }
        }

        _ch = "";
    }

    private void OnCloseParen()
    {
        if (!_isInCode) return;
        if (IsValidCloseParen(_ch)) OnMatchedCloseParen();
        else OnUnmatchedCloseParen();
    }

    private void OnTab()
    {
        if (_isInCode) _ch = "  ";
    }

    private void OnCommentChar()
    {
        if (!_isInCode) return;
        _isInComment = true;
        _commentX = _x;
        _trackingArgTabStop = null;
    }

    private void OnNewline()
    {
        _isInComment = false;
        _ch = "";
    }

    private void OnQuote()
    {
        if (_isInStr) _isInStr = false;
        else if (_isInComment)
        {
            _quoteDanger = !_quoteDanger;
            if (_quoteDanger) CacheErrorPos(ErrorQuoteDanger);
        }
        else
        {
            _isInStr = true;
            CacheErrorPos(ErrorUnclosedQuote);
        }
    }

    private void AfterBackslash()
    {
        _isEscaping = false;
        _isEscaped = true;
        if (_ch == "\n")
        {
            if (_isInCode) throw CreateError(ErrorEolBackslash);
            OnNewline();
        }
    }

    // ---- character dispatch ----

    private void OnChar()
    {
        var ch = _ch;
        _isEscaped = false;

        // What a block comment has is not code, and is not looked at.
        if (_inputX >= 0 && _inputLineNo < _block.Length && _inputX < _block[_inputLineNo].Length && _block[_inputLineNo][_inputX] && ch != "\n")
        {
            _isInCode = false;
            return;
        }

        if (_isEscaping) AfterBackslash();
        // As a bracket after a backslash is, that of an array type is only a character.
        else if (ch != "\n" && _inputX >= 0 && _inputLineNo < _inName.Length && _inputX < _inName[_inputLineNo].Length
                 && _inName[_inputLineNo][_inputX]) _isEscaped = true;
        else if (IsOpenParen(ch)) OnOpenParen();
        else if (IsCloseParen(ch)) OnCloseParen();
        else if (ch == "\"") OnQuote();
        else if (IsCommentChar(ch)) OnCommentChar();
        else if (ch == "\\") _isEscaping = true;
        else if (ch == "\t") OnTab();
        else if (ch == "\n") OnNewline();

        ch = _ch;
        _isInCode = !_isInComment && !_isInStr;
        if (IsClosable()) ResetParenTrail(_lineNo, _x + ch.Length);
        if (_trackingArgTabStop is { } state) TrackArgTabStop(state);
    }

    // ---- cursor functions ----

    private static bool IsCursorLeftOf(int cursorX, int cursorLine, int x, int lineNo) =>
        cursorLine == lineNo && x != Null && cursorX != Null && cursorX <= x;

    private static bool IsCursorRightOf(int cursorX, int cursorLine, int x, int lineNo) =>
        cursorLine == lineNo && x != Null && cursorX != Null && cursorX > x;

    private bool IsCursorInComment(int cursorX, int cursorLine) => IsCursorRightOf(cursorX, cursorLine, _commentX, _lineNo);

    private void HandleChangeDelta()
    {
        if (_changes is null || !(_smart || _mode == Paren)) return;
        if (_changes.TryGetValue(_inputLineNo, out var line) && line.TryGetValue(_inputX, out var change))
            _indentDelta += change.NewEndX - change.OldEndX;
    }

    // ---- paren trail functions ----

    private void ResetParenTrail(int lineNo, int x)
    {
        _parenTrail.LineNo = lineNo;
        _parenTrail.StartX = x;
        _parenTrail.EndX = x;
        _parenTrail.Openers = [];
        _parenTrail.Clamped = new Clamped();
    }

    private bool IsCursorClampingParenTrail(int cursorX, int cursorLine) =>
        IsCursorRightOf(cursorX, cursorLine, _parenTrail.StartX, _lineNo) && !IsCursorInComment(cursorX, cursorLine);

    // INDENT MODE: allow the cursor to clamp the paren trail
    private void ClampParenTrailToCursor()
    {
        var (startX, endX) = (_parenTrail.StartX, _parenTrail.EndX);
        if (!IsCursorClampingParenTrail(_cursorX, _cursorLine)) return;

        var newStartX = Math.Max(startX, _cursorX);
        var newEndX = Math.Max(endX, _cursorX);
        var line = _lines[_lineNo];
        var removeCount = 0;
        for (var i = startX; i < newStartX; i++)
            if (IsCloseParen(line[i].ToString())) removeCount++;

        var openers = _parenTrail.Openers;
        _parenTrail.Openers = openers.GetRange(removeCount, openers.Count - removeCount);
        _parenTrail.StartX = newStartX;
        _parenTrail.EndX = newEndX;
        _parenTrail.Clamped.Openers = openers.GetRange(0, removeCount);
        _parenTrail.Clamped.StartX = startX;
        _parenTrail.Clamped.EndX = endX;
    }

    // INDENT MODE: pops the paren trail from the stack
    private void PopParenTrail()
    {
        if (_parenTrail.StartX == _parenTrail.EndX) return;
        var openers = _parenTrail.Openers;
        while (openers.Count > 0)
        {
            _parenStack.Add(openers[^1]);
            openers.RemoveAt(openers.Count - 1);
        }
    }

    // Determine which open-paren (if any) on the parenStack should be considered the direct parent of the current line
    // (given its indentation point).
    private int GetParentOpenerIndex(int indentX)
    {
        var i = 0;
        for (; i < _parenStack.Count; i++)
        {
            var opener = Peek(_parenStack, i)!;
            var currOutside = opener.X < indentX;
            var prevIndentX = indentX - _indentDelta;
            var prevOutside = opener.X - opener.IndentDelta < prevIndentX;
            var isParent = false;

            if (prevOutside && currOutside) isParent = true;
            else if (!prevOutside && !currOutside) isParent = false;
            else if (prevOutside && !currOutside)
            {
                // POSSIBLE FRAGMENTATION
                if (_indentDelta == 0) isParent = true; // 1. PREVENT FRAGMENTATION
                else if (opener.IndentDelta == 0) isParent = false; // 2. ALLOW FRAGMENTATION
                else isParent = false; // allow the fragmentation by default
            }
            else if (!prevOutside && currOutside)
            {
                // POSSIBLE ADOPTION
                var nextOpener = Peek(_parenStack, i + 1);
                if (nextOpener is not null && nextOpener.IndentDelta <= opener.IndentDelta)
                    isParent = indentX + nextOpener.IndentDelta > opener.X; // 1. DISALLOW ADOPTION
                else if (nextOpener is not null && nextOpener.IndentDelta > opener.IndentDelta) isParent = true; // 2. ALLOW ADOPTION
                else if (_indentDelta > opener.IndentDelta) isParent = true; // 3. ALLOW ADOPTION

                if (isParent) opener.IndentDelta = 0; // Clear `indentDelta` since it is reserved for previous child lines only.
            }

            if (isParent) break;
        }

        return i;
    }

    // INDENT MODE: correct paren trail from indentation
    private void CorrectParenTrail(int indentX)
    {
        var openerIdx = GetParentOpenerIndex(indentX);
        var parens = "";
        for (var i = 0; i < openerIdx; i++)
        {
            var opener = _parenStack[^1];
            _parenStack.RemoveAt(_parenStack.Count - 1);
            _parenTrail.Openers.Add(opener);
            parens += Match(opener.Ch);
        }

        if (_parenTrail.LineNo != Null)
        {
            ReplaceWithinLine(_parenTrail.LineNo, _parenTrail.StartX, _parenTrail.EndX, parens);
            _parenTrail.EndX = _parenTrail.StartX + parens.Length;
            RememberParenTrail();
        }
    }

    // PAREN MODE: remove spaces from the paren trail
    private void CleanParenTrail()
    {
        var (startX, endX) = (_parenTrail.StartX, _parenTrail.EndX);
        if (startX == endX || _lineNo != _parenTrail.LineNo) return;

        var line = _lines[_lineNo];
        var newTrail = "";
        var spaceCount = 0;
        for (var i = startX; i < endX; i++)
        {
            if (IsCloseParen(line[i].ToString())) newTrail += line[i];
            else spaceCount++;
        }

        if (spaceCount > 0)
        {
            ReplaceWithinLine(_lineNo, startX, endX, newTrail);
            _parenTrail.EndX -= spaceCount;
        }
    }

    private void SetMaxIndent(Opener? opener)
    {
        if (opener is null) return;
        if (Peek(_parenStack, 0) is { } parent) parent.MaxChildIndent = opener.X;
        else _maxIndent = opener.X;
    }

    // PAREN MODE: append a valid close-paren to the end of the paren trail
    private void AppendParenTrail()
    {
        var opener = _parenStack[^1];
        _parenStack.RemoveAt(_parenStack.Count - 1);
        SetMaxIndent(opener);
        InsertWithinLine(_parenTrail.LineNo, _parenTrail.EndX, Match(opener.Ch).ToString());
        _parenTrail.EndX++;
        _parenTrail.Openers.Add(opener);
        UpdateRememberedParenTrail();
    }

    private void InvalidateParenTrail() => _parenTrail = new ParenTrail();

    private void CheckUnmatchedOutsideParenTrail()
    {
        if (_errorPosCache.TryGetValue(ErrorUnmatchedCloseParen, out var cache) && cache.X < _parenTrail.StartX)
            throw CreateError(ErrorUnmatchedCloseParen);
    }

    private void RememberParenTrail()
    {
        var trail = _parenTrail;
        var openers = trail.Clamped.Openers.Concat(trail.Openers).ToList();
        if (openers.Count == 0) return;
        var isClamped = trail.Clamped.StartX != Null;
        var allClamped = trail.Openers.Count == 0;
        var startX = isClamped ? trail.Clamped.StartX : trail.StartX;
        var endX = allClamped ? trail.Clamped.EndX : trail.EndX;
        _parenTrails.Add((trail.LineNo, startX, endX));
    }

    private void UpdateRememberedParenTrail()
    {
        if (_parenTrails.Count == 0 || _parenTrails[^1].Line != _parenTrail.LineNo) RememberParenTrail();
        else _parenTrails[^1] = _parenTrails[^1] with { EndX = _parenTrail.EndX };
    }

    private void FinishNewParenTrail()
    {
        if (_isInStr) InvalidateParenTrail();
        else if (_mode == Indent)
        {
            ClampParenTrailToCursor();
            PopParenTrail();
        }
        else if (_mode == Paren)
        {
            SetMaxIndent(Peek(_parenTrail.Openers, 0));
            if (_lineNo != _cursorLine) CleanParenTrail();
            RememberParenTrail();
        }
    }

    // ---- indentation functions ----

    private void AddIndent(int delta)
    {
        var origIndent = _x;
        var newIndent = origIndent + delta;
        ReplaceWithinLine(_lineNo, 0, origIndent, new string(' ', Math.Max(newIndent, 0)));
        _x = newIndent;
        _indentX = newIndent;
        _indentDelta += delta;
    }

    // Don't add opener.indentDelta if the user already added it. (happens when multiple lines are indented together)
    private bool ShouldAddOpenerIndent(Opener opener) => opener.IndentDelta != _indentDelta;

    private void CorrectIndent()
    {
        var origIndent = _x;
        var newIndent = origIndent;
        var minIndent = 0;
        var maxIndent = _maxIndent;

        if (Peek(_parenStack, 0) is { } opener)
        {
            minIndent = opener.X + 1;
            maxIndent = opener.MaxChildIndent;
            if (ShouldAddOpenerIndent(opener)) newIndent += opener.IndentDelta;
        }

        newIndent = Clamp(newIndent, minIndent, maxIndent);
        if (newIndent != origIndent) AddIndent(newIndent - origIndent);
    }

    private void OnIndent()
    {
        _indentX = _x;
        _trackingIndent = false;

        if (_quoteDanger) throw CreateError(ErrorQuoteDanger);

        if (_mode == Indent)
        {
            CorrectParenTrail(_x);
            var opener = Peek(_parenStack, 0);
            if (opener is not null && ShouldAddOpenerIndent(opener)) AddIndent(opener.IndentDelta);
        }
        else if (_mode == Paren) CorrectIndent();
    }

    private void CheckLeadingCloseParen()
    {
        if (_errorPosCache.ContainsKey(ErrorLeadingCloseParen) && _parenTrail.LineNo == _lineNo)
            throw CreateError(ErrorLeadingCloseParen);
    }

    private void OnLeadingCloseParen()
    {
        if (_mode == Indent)
        {
            if (!_options.ForceBalance)
            {
                if (_smart) throw new ExitToParenMode();
                if (!_errorPosCache.ContainsKey(ErrorLeadingCloseParen)) CacheErrorPos(ErrorLeadingCloseParen);
            }

            _skipChar = true;
        }

        if (_mode == Paren)
        {
            if (!IsValidCloseParen(_ch))
            {
                if (_smart) _skipChar = true;
                else throw CreateError(ErrorUnmatchedCloseParen);
            }
            else if (IsCursorLeftOf(_cursorX, _cursorLine, _x, _lineNo))
            {
                ResetParenTrail(_lineNo, _x);
                OnIndent();
            }
            else
            {
                AppendParenTrail();
                _skipChar = true;
            }
        }
    }

    private void OnCommentLine()
    {
        var parenTrailLen = _parenTrail.Openers.Count;

        // restore the openers matching the previous paren trail
        if (_mode == Paren)
            for (var i = 0; i < parenTrailLen; i++) _parenStack.Add(Peek(_parenTrail.Openers, i)!);

        var openerIdx = GetParentOpenerIndex(_x);
        if (Peek(_parenStack, openerIdx) is { } opener && ShouldAddOpenerIndent(opener)) AddIndent(opener.IndentDelta);

        // repop the openers matching the previous paren trail
        if (_mode == Paren)
            for (var i = 0; i < parenTrailLen; i++) _parenStack.RemoveAt(_parenStack.Count - 1);
    }

    private void CheckIndent()
    {
        if (IsCloseParen(_ch)) OnLeadingCloseParen();
        else if (IsCommentChar(_ch))
        {
            // comments don't count as indentation points
            OnCommentLine();
            _trackingIndent = false;
        }
        else if (_ch is not ("\n" or " " or "\t")) OnIndent();
    }

    private int TabStopLine => _selectionStartLine != Null ? _selectionStartLine : _cursorLine;

    private ParinferTabStop MakeTabStop(Opener opener) =>
        new(opener.Ch, opener.X, opener.LineNo, opener.ArgX >= 0 ? opener.ArgX : null);

    private void SetTabStops()
    {
        if (TabStopLine != _lineNo) return;
        foreach (var opener in _parenStack) _tabStops.Add(MakeTabStop(opener));

        if (_mode == Paren)
            for (var i = _parenTrail.Openers.Count - 1; i >= 0; i--) _tabStops.Add(MakeTabStop(_parenTrail.Openers[i]));

        // remove argX if it falls to the right of the next stop
        for (var i = 1; i < _tabStops.Count; i++)
        {
            var currentX = _tabStops[i].X;
            var prev = _tabStops[i - 1];
            if (prev.ArgX is { } argX && argX >= currentX) _tabStops[i - 1] = prev with { ArgX = null };
        }
    }

    // ---- high-level processing functions ----

    private void ProcessChar(string ch)
    {
        var origCh = ch;
        _ch = ch;
        _skipChar = false;

        HandleChangeDelta();
        if (_trackingIndent) CheckIndent();

        if (_skipChar) _ch = "";
        else OnChar();

        CommitChar(origCh);
    }

    private void ProcessLine(int lineNo)
    {
        _startsInBlock = _opensInBlock[lineNo];
        InitLine();

        var line = _inputLines[lineNo];
        _lines.Add(line);
        SetTabStops();

        for (var x = 0; x < line.Length; x++)
        {
            _inputX = x;
            ProcessChar(line[x].ToString());
        }

        ProcessChar("\n"); // inputX stays where the last character was, as in the library

        if (!_options.ForceBalance)
        {
            CheckUnmatchedOutsideParenTrail();
            CheckLeadingCloseParen();
        }

        if (_lineNo == _parenTrail.LineNo) FinishNewParenTrail();
    }

    private void FinalizeResult()
    {
        if (_quoteDanger) throw CreateError(ErrorQuoteDanger);
        if (_isInStr) throw CreateError(ErrorUnclosedQuote);
        if (_parenStack.Count > 0 && _mode == Paren) throw CreateError(ErrorUnclosedParen);
        if (_mode == Indent)
        {
            InitLine();
            OnIndent();
        }

        _success = true;
    }

    private ParinferResult Run()
    {
        ParinferError? error = null;
        try
        {
            for (var i = 0; i < _inputLines.Length; i++)
            {
                _inputLineNo = i;
                ProcessLine(i);
            }

            FinalizeResult();
        }
        catch (ExitToParenMode)
        {
            return Process(_text, _options, Paren, _smart);
        }
        catch (ParinferException e)
        {
            error = e.Error;
        }

        return Public(error);
    }

    private ParinferResult Public(ParinferError? error)
    {
        var ending = _text.Contains('\r') ? "\r\n" : "\n";
        int? Pos(int v) => v == Null ? null : v;
        var trails = _parenTrails.Select(t => new ParinferParenTrail(t.Line, t.StartX, t.EndX)).ToList();
        if (_success) return new(string.Join(ending, _lines), Pos(_cursorX), Pos(_cursorLine), true, null, _tabStops, trails);
        return _options.PartialResult
            ? new(string.Join(ending, _lines), Pos(_cursorX), Pos(_cursorLine), false, error, [], trails)
            : new(_text, Pos(_origCursorX), Pos(_origCursorLine), false, error, [], null);
    }

    internal static ParinferResult Process(string text, ParinferOptions options, string mode, bool smart) =>
        new ParinferEngine(text, options, mode, smart).Run();

    internal static ParinferResult IndentMode(string text, ParinferOptions options) => Process(text, options, Indent, false);

    internal static ParinferResult ParenMode(string text, ParinferOptions options) => Process(text, options, Paren, false);

    internal static ParinferResult SmartMode(string text, ParinferOptions options) =>
        Process(text, options, Indent, options.SelectionStartLine is null);
}
