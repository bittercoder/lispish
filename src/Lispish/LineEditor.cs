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
/// without those brackets, so that the form goes on to the next line, which starts indented.
/// </summary>
public sealed class LineEditor(Func<ConsoleKeyInfo> readKey, TextWriter output, Func<int> width, bool color = true,
    Func<string, int, Completions>? complete = null, Func<bool>? keyWaiting = null,
    Func<string, int, Completions>? completeAll = null, Func<string, string, string?>? document = null,
    Func<string, int, SignatureLine?>? signature = null, bool parinfer = false)
{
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

    /// <summary>Reads a line, or null at the end of input.</summary>
    /// <param name="prompt">Shown before the line.</param>
    /// <param name="before">The lines this one continues, which affect how it is coloured.</param>
    public string? ReadLine(string prompt, string before = "")
    {
        _line.Clear();
        _cursor = _cursorRow = 0;
        Close();
        if (parinfer && before.Length > 0)
        {
            // A line that goes on from earlier ones starts where the form that is open there has its body.
            var indent = Parinfer.NextIndent(before, before.Length);
            _line.Append(indent);
            _cursor = indent.Length;
            Infer(before);
        }

        var recalled = _history.Count; // which line of the history is shown; the count means the new one
        var draft = "";
        Draw(prompt, before);

        while (true)
        {
            var key = readKey();
            var control = key.Modifiers.HasFlag(ConsoleModifiers.Control);
            var enter = key.Key == ConsoleKey.Enter || key.KeyChar is '\r' or '\n';
            if (enter && _chosen) Accept();
            else if (enter)
            {
                Close();
                // To go on to another line, the brackets that were put in are left out, so that the form is open.
                if (parinfer && (key.Modifiers.HasFlag(ConsoleModifiers.Alt) || key.KeyChar == '\n')
                    && _line.ToString(_cursor, _line.Length - _cursor).All(c => c is ')' or '}' or ' '))
                    _line.Length = _cursor;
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
                else if (key.Key == ConsoleKey.Home || control && key.Key == ConsoleKey.A) _cursor = 0;
                else if (key.Key == ConsoleKey.End || control && key.Key == ConsoleKey.E) _cursor = _line.Length;
                else if (control && key.Key == ConsoleKey.U) Replace("");
                else if (key.Key is ConsoleKey.UpArrow or ConsoleKey.DownArrow)
                {
                    var next = recalled + (key.Key == ConsoleKey.UpArrow ? -1 : 1);
                    if (next < 0 || next > _history.Count) continue;
                    if (recalled == _history.Count) draft = _line.ToString();
                    recalled = next;
                    Replace(recalled == _history.Count ? draft : _history[recalled]);
                }
                else continue;

                Close();
            }

            if (edited && parinfer) Infer(before);
            if (edited) Suggest(before);
            Draw(prompt, before);
        }
    }

    // Puts in the closing brackets that the indentation calls for. The lines before this one cannot be changed, so
    // what they leave open is closed here, after the cursor.
    private void Infer(string before)
    {
        var earlier = before.Length == 0 ? "" : before + "\n";
        var (result, at) = Parinfer.IndentMode(earlier + _line, earlier.Length + _cursor);
        var rowStart = result.LastIndexOf('\n') + 1;
        var row = result[rowStart..];
        var cursor = Math.Clamp(at - rowStart, 0, row.Length);
        if (earlier.Length > 0 && Brackets.Closers(earlier + row, earlier.Length + row.Length) is { Length: > 0 } rest) row += rest;
        _line.Clear().Append(row);
        _cursor = cursor;
    }

    private void Insert(char c) => _line.Insert(_cursor++, c);

    private void Close() => (_menu, _selected, _chosen) = (Completions.None, 0, false);

    // Asks what could be typed at the cursor, seeing the lines this one continues too.
    private void Suggest(string before, Func<string, int, Completions>? source = null)
    {
        Close();
        source ??= complete;
        if (source is null) return;

        var earlier = before.Length == 0 ? "" : before + "\n";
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
    }

    // A character outside the Basic Multilingual Plane is two chars, which are moved over and deleted together.
    private int WidthBefore(int i) => i == 0 ? 0 : i > 1 && char.IsSurrogatePair(_line[i - 2], _line[i - 1]) ? 2 : 1;

    private int WidthAt(int i) =>
        i == _line.Length ? 0 : i + 1 < _line.Length && char.IsSurrogatePair(_line[i], _line[i + 1]) ? 2 : 1;

    // Redraws the prompt and line, which may wrap over several rows, and puts the cursor where it belongs.
    private void Draw(string prompt, string before)
    {
        var line = _line.ToString();
        _before = before;
        var shown = !color ? line
            : before.Length == 0 ? Highlighter.Render(line)
            : Highlighter.Render(before + "\n" + line, before.Length + 1);

        if (_cursorRow > 0) output.Write($"\u001b[{_cursorRow}A");
        output.Write("\r\u001b[J"); // clear from here to the bottom of the screen
        output.Write(prompt + shown);

        var columns = Math.Max(width(), 1);
        var end = prompt.Length + line.Length;
        // A terminal does not move to the next row until something is written there.
        if (end % columns == 0) output.Write("\r\n");
        var lastRow = end / columns + DrawMenu(columns, onNewRow: end % columns == 0);

        var cursor = prompt.Length + _cursor;
        _cursorRow = cursor / columns;
        var up = lastRow - _cursorRow;
        if (up > 0) output.Write($"\u001b[{up}A");
        output.Write('\r');
        if (cursor % columns > 0) output.Write($"\u001b[{cursor % columns}C");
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
        var earlier = _before.Length == 0 ? "" : _before + "\n";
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
            if (call.Hint is { Length: > 0 } hint)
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
