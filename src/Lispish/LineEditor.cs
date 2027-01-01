using System.Text;

namespace Lispish;

/// <summary>
/// Reads a line a key at a time, colouring it as it is typed. It works on any source of keys, so it can be driven
/// from tests. The arrows, Home, End, Backspace and Delete edit the line, Up and Down recall earlier lines, Ctrl+A,
/// Ctrl+E and Ctrl+U move to the start, move to the end and clear, Ctrl+] adds the brackets that finish the forms open at the cursor, and Ctrl+D on an empty line ends the input. Given a
/// completer, suggestions are listed below the line as it is typed: Up and Down choose one, Tab takes it and Esc closes
/// the list. Tab also opens it, and so does Ctrl+Space, which lists every name even where none has been started. Enter takes a suggestion too once Up or Down has been used, and otherwise ends the
/// line as usual. With parinfer, the closing brackets that the forms being typed need are put after the cursor as it is typed
/// (Parinfer's Indent Mode: see <see cref="Lispish.Parinfer"/>), Enter takes the line as it is, and Alt+Enter or Ctrl+J takes it
/// without those brackets, so that the form goes on to the next line, which starts indented. Given a way to tell whether the
/// input is finished (<c>incomplete</c>), the line being edited can be several: Enter on input that is not finished starts a
/// new line in it (with parinfer, Enter takes the input only at its end, and Alt+Enter or Ctrl+J starts a line anywhere), Up and
/// Down move between its lines before they recall earlier input, and Home and End are of the line the cursor is in.
/// </summary>
public sealed class LineEditor(Func<ConsoleKeyInfo> readKey, TextWriter output, Func<int> width, bool color = true,
    Func<string, int, Completions>? complete = null, Func<bool>? keyWaiting = null,
    Func<string, int, Completions>? completeAll = null, Func<string, string, string?>? document = null,
    Func<string, int, SignatureLine?>? signature = null, bool parinfer = false,
    Func<string, bool>? incomplete = null, string continuation = Repl.ContinuationPrompt)
{
    // The forms that what is typed is coloured by, with the macros of the session; null for the language's own.
    internal Func<FormRegistry>? Forms { get; init; }

    private const int MenuRows = 8;
    private const int DocumentationRows = 5;

    private string _text = ""; // the text that the menu was made for, with the lines this one continues
    private string _before = ""; // the lines that this one continues, as drawn last
    private Completions _menu = Completions.None;
    private int _selected;
    private bool _chosen; // whether Up or Down has been used on the menu
    private readonly System.Collections.Generic.List<string> _history = [];
    private readonly StringBuilder _line = new();
    private int _cursor;
    private int _cursorRow; // how far below the prompt's first row the terminal's cursor was left
    private string _seen = ""; // the text and cursor before the edit that is being dealt with, which Smart Mode needs
    private int _seenCursor;
    private string _held = ""; // the closing brackets that inference put after the cursor, while editing carries on in front of them

    /// <summary>Reads a line, or null at the end of input.</summary>
    /// <param name="prompt">Shown before the line.</param>
    /// <param name="before">The lines this one continues, which affect how it is coloured.</param>
    public string? ReadLine(string prompt, string before = "")
    {
        _line.Clear();
        _cursor = _cursorRow = 0;
        (_seen, _seenCursor, _held) = ("", 0, "");
        Close();
        if (parinfer && before.Length > 0)
        {
            // A line that goes on from earlier ones starts where the form that is open there has its body.
            var indent = Parinfer.NextIndent(before, before.Length);
            _line.Append(indent);
            _cursor = indent.Length;
            Infer(before);
            (_seen, _seenCursor) = (_line.ToString(), _cursor);
        }

        var recalled = _history.Count; // which line of the history is shown; the count means the new one
        var draft = "";
        Draw(prompt, before);

        while (true)
        {
            var key = readKey();
            var control = key.Modifiers.HasFlag(ConsoleModifiers.Control);
            var enter = key.Key == ConsoleKey.Enter || key.KeyChar is '\r' or '\n';
            // Where parinfer or an input that is not finished call for it, Enter starts a new line in the input instead of ending it.
            var multiline = incomplete is not null;
            var soft = parinfer && (key.Modifiers.HasFlag(ConsoleModifiers.Alt) || key.KeyChar == '\n'); // Alt+Enter or Ctrl+J
            var goOn = enter && !_chosen && multiline && (soft || incomplete!(Earlier(before) + _line) || parinfer && !AtEnd());
            if (enter && _chosen) Accept();
            else if (goOn)
            {
                Close();
                NewLine(before);
                if (parinfer) Infer(before);
                _seen = _line.ToString();
                _seenCursor = _cursor;
                Draw(prompt, before);
                continue;
            }
            else if (enter)
            {
                Close();
                // To go on to another line, the brackets that were put in are left out, so that the form is open.
                if (soft && !multiline && AtEnd()) _line.Length = _cursor;
                _cursor = _line.Length;
                Draw(prompt, before);
                output.WriteLine();
                var line = _line.ToString();
                if (line.Length > 0) _history.Add(line);
                return line;
            }

            if (control && key.Key == ConsoleKey.D && _line.Length == 0) return null;

            var open = _menu.Items.Count > 0;
            var edited = false;
            if (enter) { }
            else if (open && key.Key is ConsoleKey.UpArrow or ConsoleKey.DownArrow)
            {
                var step = key.Key == ConsoleKey.UpArrow ? -1 : 1;
                _selected = (_selected + step + _menu.Items.Count) % _menu.Items.Count;
                _chosen = true;
            }
            else if (key.Key == ConsoleKey.Escape) Close();
            else if (key.KeyChar == '\u001d' || control && key.Key == ConsoleKey.Oem6)
            {
                // Ctrl+] finishes the forms that are open at the cursor, which can be open since earlier lines.
                if (Brackets.Closers(before + _line, before.Length + _cursor) is { Length: > 0 } closers)
                {
                    _line.Insert(_cursor, closers);
                    _cursor += closers.Length;
                    edited = true;
                }
                else Close();
            }
            else if (control && key.Key == ConsoleKey.Spacebar) Suggest(before, completeAll);
            else if (key.KeyChar == '\t')
            {
                // More input already waiting means the tab was pasted, so it is only space between words.
                var pasted = keyWaiting?.Invoke() == true;
                if (open && !pasted) Accept();
                else if (pasted)
                {
                    Insert(' ');
                    edited = true;
                }
                else
                {
                    Suggest(before);
                    if (_menu.Items.Count == 1) Accept();
                    else if (_menu.Items.Count == 0)
                    {
                        Insert(' ');
                        edited = true;
                    }
                }
            }
            else if (key.Key == ConsoleKey.Delete)
            {
                _line.Remove(_cursor, WidthAt(_cursor));
                edited = true;
            }
            else if (key.Key == ConsoleKey.Backspace)
            {
                var size = WidthBefore(_cursor);
                _line.Remove(_cursor -= size, size);
                edited = true;
            }
            else if (!char.IsControl(key.KeyChar))
            {
                Insert(key.KeyChar);
                edited = true;
            }
            else
            {
                if (key.Key == ConsoleKey.LeftArrow) _cursor -= WidthBefore(_cursor);
                else if (key.Key == ConsoleKey.RightArrow) _cursor += WidthAt(_cursor);
                else if (key.Key == ConsoleKey.Home || control && key.Key == ConsoleKey.A) _cursor = LineStart();
                else if (key.Key == ConsoleKey.End || control && key.Key == ConsoleKey.E) _cursor = LineEnd();
                else if (control && key.Key == ConsoleKey.U) Replace("");
                else if (key.Key == ConsoleKey.UpArrow && LineStart() > 0) MoveToRow(-1);
                else if (key.Key == ConsoleKey.DownArrow && LineEnd() < _line.Length) MoveToRow(1);
                else if (key.Key is ConsoleKey.UpArrow or ConsoleKey.DownArrow)
                {
                    var next = recalled + (key.Key == ConsoleKey.UpArrow ? -1 : 1);
                    if (next < 0 || next > _history.Count) continue;
                    if (recalled == _history.Count) draft = _line.ToString();
                    recalled = next;
                    Replace(recalled == _history.Count ? draft : _history[recalled]);
                }
                else continue;

                _held = ""; // the same closers at another place may be ones that were typed
                Close();
            }

            if (edited && parinfer) Infer(before);
            if (edited) Suggest(before);
            _seen = _line.ToString();
            _seenCursor = _cursor;
            Draw(prompt, before);
        }
    }

    // Puts in the closing brackets that the indentation calls for. The lines before this one cannot be changed, so
    // what they leave open is closed here, after the cursor.
    private void Infer(string before)
    {
        var typed = _line.ToString();
        // The brackets that are waiting are left after the cursor until the comment is ended in front of them.
        if (Parinfer.InBlockComment(Earlier(before) + typed[.._cursor])) return;
        var from = Math.Min(_cursor, _seenCursor);
        var atCursor = typed.AsSpan(_cursor).StartsWith(_held) && typed.AsSpan(0, from).SequenceEqual(_seen.AsSpan(0, from))
            && typed.AsSpan(_cursor).SequenceEqual(_seen.AsSpan(_seenCursor));
        if (!atCursor) _held = "";

        // A comment would take in the brackets that are waiting after the cursor, so they are inferred afresh, before it.
        // A ';' in a string is taken for one too, which does no harm.
        var rowBefore = typed.AsSpan(0, _cursor);
        var dropped = rowBefore[(rowBefore.LastIndexOf('\n') + 1)..].Contains(';') ? _held.Length : 0;
        var text = typed.Remove(_cursor, dropped);
        var existing = ClosersAt(text, _cursor);

        if (before.Length == 0)
        {
            // All of the input can be changed, so the whole of Smart Mode applies.
            var done = Parinfer.Apply(Parinfer.Mode.Smart, _seen.Remove(_seenCursor, dropped), text, _cursor, _seenCursor);
            if (!done.Success) return;
            _line.Clear().Append(done.Text);
            _cursor = done.Cursor;
        }
        else
        {
            var earlier = before + "\n"; // not empty, which was dealt with above
            var (result, at) = Parinfer.IndentMode(earlier + text, earlier.Length + _cursor);
            var rowStart = result.LastIndexOf('\n') + 1;
            var row = result[rowStart..];
            var cursor = Math.Clamp(at - rowStart, 0, row.Length);
            // A line that is only a comment would take them in.
            if (!row.TrimStart().StartsWith(';')
                && Brackets.Closers(earlier + row, earlier.Length + row.Length) is { Length: > 0 } rest) row += rest;
            _line.Clear().Append(row);
            _cursor = cursor;
        }

        var now = ClosersAt(_line.ToString(), _cursor);
        var kept = dropped == 0 && existing.StartsWith(_held, StringComparison.Ordinal) ? _held.Length : 0;
        // Fewer than there were, as one was typed over or its opener deleted: those still waiting are at the end.
        _held = now.EndsWith(existing, StringComparison.Ordinal) ? now[..(now.Length - existing.Length + kept)]
            : now[^Math.Min(now.Length, _held.Length)..];
    }

    // The closing brackets that follow the position.
    private static string ClosersAt(string text, int position)
    {
        var end = position;
        while (end < text.Length && text[end] is ')' or ']' or '}') end++;
        return text[position..end];
    }

    // The input before the line being edited, with the new line that ends it, or nothing if there is none.
    private static string Earlier(string before) => before.Length == 0 ? "" : before + "\n";

    // Whether nothing but closing brackets and spaces follows the cursor, as at the end of what was typed.
    private bool AtEnd() => _line.ToString(_cursor, _line.Length - _cursor).All(c => c is ')' or ']' or '}' or ' ' or '\n' or '\t');

    // Starts a new line at the cursor, indented as the form there has its body when parinfer is on.
    private void NewLine(string before)
    {
        var earlier = Earlier(before);
        var indent = parinfer ? Parinfer.NextIndent(earlier + _line, earlier.Length + _cursor) : "";
        _line.Insert(_cursor, "\n" + indent);
        _cursor += 1 + indent.Length;
    }

    // Where the line that the cursor is in starts, and ends, in the input.
    private int LineStart() => _line.ToString(0, _cursor).LastIndexOf('\n') + 1;

    private int LineEnd()
    {
        var next = _line.ToString().IndexOf('\n', _cursor);
        return next < 0 ? _line.Length : next;
    }

    // Up or down a line, to the same column or the end of the line if that is not as far.
    private void MoveToRow(int step)
    {
        var text = _line.ToString();
        var column = _cursor - LineStart();
        if (step < 0)
        {
            var end = LineStart() - 1; // the new line before this one
            var start = text.LastIndexOf('\n', Math.Max(end - 1, 0)) + 1;
            if (end == 0) start = 0;
            _cursor = Math.Min(start + column, end);
        }
        else
        {
            var start = LineEnd() + 1;
            var next = text.IndexOf('\n', start);
            _cursor = Math.Min(start + column, next < 0 ? text.Length : next);
        }
    }

    private void Insert(char c) => _line.Insert(_cursor++, c);

    private void Close() => (_menu, _selected, _chosen) = (Completions.None, 0, false);

    // Asks what could be typed at the cursor, seeing the lines this one continues too.
    private void Suggest(string before, Func<string, int, Completions>? source = null)
    {
        Close();
        source ??= complete;
        if (source is null) return;

        var earlier = Earlier(before);
        _text = earlier + _line;
        var found = source(_text, earlier.Length + _cursor);
        if (found.Items.Count > 0) _menu = found with { Start = found.Start - earlier.Length };
    }

    private void Accept()
    {
        var item = _menu.Items[_selected];
        _line.Remove(_menu.Start, _cursor - _menu.Start).Insert(_menu.Start, item);
        _cursor = _menu.Start + item.Length;
        Close();
    }

    private void Replace(string text)
    {
        _line.Clear().Append(text);
        _cursor = text.Length;
        _held = "";
    }

    // A character outside the Basic Multilingual Plane is two chars, which are moved over and deleted together.
    private int WidthBefore(int i) => i == 0 ? 0 : i > 1 && char.IsSurrogatePair(_line[i - 2], _line[i - 1]) ? 2 : 1;

    private int WidthAt(int i) =>
        i == _line.Length ? 0 : i + 1 < _line.Length && char.IsSurrogatePair(_line[i], _line[i + 1]) ? 2 : 1;

    // Redraws the prompt and the lines of the input, each of which may wrap over several rows, and puts the cursor where it belongs.
    private void Draw(string prompt, string before)
    {
        var text = _line.ToString();
        _before = before;
        var earlier = Earlier(before);
        var rows = text.Split('\n');
        var columns = Math.Max(width(), 1);
        var whole = earlier + text;
        var styles = color
            ? Highlighter.Classify(whole, names: false, Forms?.Invoke() ?? Evaluator.CoreForms)
            : null;

        if (_cursorRow > 0) output.Write($"\u001b[{_cursorRow}A");
        output.Write("\r\u001b[J"); // clear from here to the bottom of the screen

        // The rows on the screen that the lines before the last one take, and where the cursor is among them.
        var (screenRows, offset) = (0, 0);
        var (cursorRow, cursorColumn) = (0, 0);
        var lastEnd = 0;
        for (var r = 0; r < rows.Length; r++)
        {
            var lead = r == 0 ? prompt : continuation;
            var row = rows[r];
            // Each line is coloured as part of the whole, and ends where the text goes on to the next.
            var shown = styles is null ? row : Highlighter.Render(whole, earlier.Length + offset, styles);
            if (color && shown.IndexOf('\n') is var cut and >= 0) shown = shown[..cut] + "\u001b[0m";
            if (r > 0) output.Write("\r\n");
            output.Write(lead + shown);

            var width1 = lead.Length + row.Length;
            if (_cursor >= offset && _cursor <= offset + row.Length && cursorRow == 0 && cursorColumn == 0)
            {
                var at = lead.Length + _cursor - offset;
                (cursorRow, cursorColumn) = (screenRows + at / columns, at % columns);
            }

            if (r == rows.Length - 1) lastEnd = width1;
            else screenRows += Math.Max(1, (width1 + columns - 1) / columns);
            offset += row.Length + 1;
        }

        // A terminal does not move to the next row until something is written there.
        if (lastEnd % columns == 0 && lastEnd > 0) output.Write("\r\n");
        var lastRow = screenRows + lastEnd / columns + DrawMenu(columns, onNewRow: lastEnd % columns == 0 && lastEnd > 0);

        _cursorRow = cursorRow;
        var up = lastRow - cursorRow;
        if (up > 0) output.Write($"\u001b[{up}A");
        output.Write('\r');
        if (cursorColumn > 0) output.Write($"\u001b[{cursorColumn}C");
        output.Flush();
    }

    // Writes how the call at the cursor is written, then the suggestions around the chosen one and what is written of it, and
    // gives the number of rows the cursor moved down in doing so.
    private int DrawMenu(int columns, bool onNewRow)
    {
        var rows = 0;
        var fresh = onNewRow; // the cursor is already on an empty row, which the first thing written takes
        void NewRow()
        {
            if (fresh) fresh = false;
            else
            {
                output.Write("\r\n");
                rows++;
            }
        }

        // How the call that the cursor is in is written, with the part to write next marked, whenever there is one.
        var earlier = Earlier(_before);
        if (signature?.Invoke(earlier + _line, earlier.Length + _cursor) is { } call)
        {
            var shown = "  " + call.Label;
            if (shown.Length >= columns) shown = shown[..(columns - 1)];
            if (call.Active < call.Parameters.Count)
            {
                var (from, to) = (call.Parameters[call.Active].Start + 2, call.Parameters[call.Active].End + 2);
                if (to <= shown.Length)
                    shown = color
                        ? shown[..from] + "\u001b[7m" + shown[from..to] + "\u001b[0m" + shown[to..]
                        : shown[..from] + "‹" + shown[from..to] + "›" + shown[to..];
            }

            NewRow();
            output.Write(shown);
            foreach (var hint in new[] { call.Hint, call.Result }.Where(h => h is { Length: > 0 }))
            {
                var hinted = "  " + hint;
                if (hinted.Length >= columns) hinted = hinted[..(columns - 1)];
                NewRow();
                output.Write(color ? $"\u001b[2m{hinted}\u001b[0m" : hinted);
            }
        }

        var first = Math.Max(0, _selected - MenuRows + 1);
        var nameWidth = _menu.Items.Count == 0 ? 0 : _menu.Items.Max(item => item.Length);
        var marked = _menu.Kinds is not null && _menu.Kinds.Any(k => k is not null);
        var count = Math.Min(MenuRows, _menu.Items.Count - first);
        for (var i = first; i < first + count; i++)
        {
            NewRow();
            var mark = !marked ? "" : _menu.Kind(i) is { } kind ? CompletionKinds.Mark(kind) + " " : "  ";
            var name = (i == _selected ? "> " : "  ") + mark + _menu.Items[i];
            var row = _menu.Detail(i) is { Length: > 0 } detail ? name.PadRight(nameWidth + 2 + mark.Length) + "  " + detail : name;
            // A row that filled the width could leave the cursor on the next one.
            if (row.Length >= columns) row = row[..(columns - 1)];
            // What a name is is dimmed, unless the row is shown in reverse.
            var detailAt = nameWidth + 4 + mark.Length;
            if (color && i != _selected && row.Length > detailAt)
                row = row[..detailAt] + $"\u001b[2m{row[detailAt..]}\u001b[0m";
            output.Write(color && i == _selected ? $"\u001b[7m{row}\u001b[0m" : row);
        }

        if (count == 0 || document is null || _menu.Items[_selected] is not { } chosen) return rows;

        // What is written of the chosen name, a few lines of it, under the list.
        var written = document(chosen, _text)?.Split('\n').Select(l => l.TrimEnd('\r')).SkipWhile(l => l.Length == 0).Take(DocumentationRows).ToList();
        foreach (var line in written ?? [])
        {
            var shown = "  " + line;
            if (shown.Length >= columns) shown = shown[..(columns - 1)];
            NewRow();
            output.Write(color ? $"\u001b[2m{shown}\u001b[0m" : shown);
        }

        return rows;
    }
}
