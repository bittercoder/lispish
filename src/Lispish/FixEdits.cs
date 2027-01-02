using System.Buffers;
using System.Collections.Immutable;

namespace Lispish;

/// <summary>
/// Works out the edits for the fixes that Lispish itself proposes. An edit is only made to text that is checked to say
/// what the error is about, so code that a macro made, or that has changed, gets no fix rather than a wrong one. All of
/// this is done only when an error is shown.
/// </summary>
internal static class FixEdits
{
    private static readonly SearchValues<char> AfterName = SearchValues.Create("()[]\";");

    /// <summary>
    /// A fix for each name that was probably meant by one that is written at a position, on its own or as part of a
    /// word such as s.Lenght. A list at the position is looked at by what it starts with.
    /// </summary>
    public static IReadOnlyList<Fix> Renames(SourcePosition at, string written, IReadOnlyList<string> meant)
    {
        // A name that starts with % is for the libraries' own use.
        var names = meant.Where(n => !n.Contains('%')).ToList();
        var sure = names.Count == 1 ? Confidence.Likely : Confidence.Suggestion;
        return names.Select(name => Rename(at, written, name, sure)).OfType<Fix>().ToList();
    }

    /// <summary>A fix that changes one name, or keyword, at a position. Null if it is not written there.</summary>
    public static Fix? Rename(SourcePosition at, string written, string meant, Confidence confidence)
    {
        if (SourceStore.TextFrom(at) is not var (source, offset) || !SourceReading.TakesFixes(source, offset))
            return null;
        var text = source.Text;
        var reader = SourceReading.At(source, offset);
        while (offset < text.Length && (text[offset] is '(' or '[' || reader.IsBlank(text[offset]))) offset++;

        var end = Scanning.EndOfName(text, offset, offset, AfterName);
        var index = text[offset..end].LastIndexOf(written, StringComparison.Ordinal);
        if (index < 0) return null;

        var (from, to) = (offset + index, offset + index + written.Length);
        if (from > offset && text[from - 1] is not ('.' or '/' or ':' or '-' or '\'') || to < end && text[to] is not ('.' or ':' or '<'))
            return null;
        return new Fix($"Did you mean {meant}?", [new Edit(PositionOf(at, text, from), written.Length, meant)], confidence);
    }

    /// <summary>A fix that adds a line, such as a require, at a position that starts a line.</summary>
    public static Fix? Insert(SourcePosition at, string text, string title, Confidence confidence) =>
        SourceStore.TextFrom(at) is var (source, offset) && !SourceReading.TakesFixes(source, offset)
            ? null
            : new(title, [new Edit(at, 0, text)], confidence);

    /// <summary>
    /// A fix that makes the form written at a position into another, changing as little of the text as will do it, so
    /// that its layout and comments are kept. Null if the form written there is not <paramref name="written"/>.
    /// </summary>
    public static Fix? Rewrite(
        SourcePosition at, SExprBase written, SExprBase corrected, string title, Confidence confidence)
    {
        if (WrittenAt(at, written) is not var (source, start, form, reader, read)) return null;
        var wanted = corrected.ToSyntax();
        var changes = new System.Collections.Generic.List<(int At, int Length, string Text)>();
        if (!Changes(reader, form, read, corrected, changes) || Read(Made(form, changes))?.ToSyntax() != wanted)
        {
            // Writing it all again loses the layout, so it is only done to what is on one line.
            if (form.Contains('\n')) return null;
            changes = [(0, form.Length, Write(corrected, reader))];
        }

        return Made(at, source, start, changes, title, confidence);
    }

    /// <summary>Code as it is written where a reader reads it, which may spell an unquote its own way.</summary>
    public static string Write(SExprBase code, ILispReader reader) => Spelled(code, reader).ToSyntax();

    private static SExprBase Spelled(SExprBase code, ILispReader reader)
    {
        SExprBase Inner(SExprBase item) => Spelled(item, reader);
        return code switch
        {
            List { Count: 2, First: Symbol { Package: null, Name: "unquote" } } list =>
                new Symbol(reader.Unquote + Write(list[1], reader)),
            List { Count: 2, First: Symbol { Package: null, Name: "unquote-splicing" } } list =>
                new Symbol(reader.UnquoteSplicing + Write(list[1], reader)),
            List list => new List(list.Select(Inner).ToArray()),
            VectorValue vector => VectorValue.Of(vector.Items.Select(Inner).ToArray()),
            SetValue set => new SetValue(set.Items.Select(Inner).ToImmutableHashSet()),
            MapValue map => new MapValue(map.Items.ToImmutableDictionary(e => Inner(e.Key), e => Inner(e.Value))),
            _ => code
        };
    }

    /// <summary>
    /// A fix that makes (define (name parameter...) body...), at the position of the form, into
    /// (head name [parameter...] body...). Null if that is not what is written there.
    /// </summary>
    public static Fix? Signature(List form, string head, List signature, string title)
    {
        if (WrittenAt(form.Position, form) is not (var source, var start, var text, var reader, List read)) return null;
        var written = (List)read.Rest.First;
        if (Where(reader, text, read.First) is not var (headAt, headEnd)
            || Where(reader, text, written) is not var (open, close)
            || Where(reader, text, written.First) is not var (_, nameEnd))
            return null;

        var changes = new System.Collections.Generic.List<(int At, int Length, string Text)>
        {
            (headAt, headEnd - headAt, head), (open, 1, "")
        };
        if (written.Rest.IsEmpty) changes.Add((nameEnd, close - nameEnd, " []"));
        else if (Where(reader, text, written.Rest.First) is var (parameters, _))
            changes.AddRange([(parameters, 0, "["), (close - 1, 1, "]")]);

        var wanted = new List([
            new Symbol(head), signature.First, VectorValue.Of(signature.Rest.ToArray()), .. form.Rest.Rest
        ]);
        return Read(Made(text, changes))?.ToSyntax() != wanted.ToSyntax()
            ? null
            : Made(form.Position, source, start, changes, title, Confidence.Certain);
    }

    /// <summary>
    /// A fix that moves what is written from one position to the end of the expression at another out of the list that
    /// starts at <paramref name="list"/>, to just after it. Null if that is not how it is written.
    /// </summary>
    public static Fix? MoveOut(SourcePosition list, SourcePosition first, SourcePosition last, string title, Confidence confidence)
    {
        if (!list.IsKnown || !first.IsKnown || !last.IsKnown || SourceStore.TextFrom(list) is not var (source, start)
            || !SourceReading.TakesFixes(source, start) || Parser.EndOfExpression(source, start) is not { } end)
            return null;

        var text = source.Text[start..end];
        var reader = SourceReading.At(source, start);
        if (Fix.OffsetOf(source.Text, first) is not { } from || Fix.OffsetOf(source.Text, last) is not { } at
            || from <= start || at <= from || reader.EndOfExpression(source.Text, at) is not { } upTo || upTo >= end)
            return null;

        var moved = source.Text[from..upTo];
        // A comment between them would take the rest of the line with it.
        if (moved.Contains(';')) return null;
        return Made(list, source, start, [Removal(text, from - start, upTo - start), (end - start, 0, " " + moved)], title,
            confidence);
    }

    // The text of the form written at a position, if it reads as the expected one, so that editing it is safe.
    private static (SourceText Source, int Start, string Text, ILispReader Reader, SExprBase Read)? WrittenAt(
        SourcePosition at, SExprBase expected)
    {
        if (SourceStore.TextFrom(at) is not var (source, start) || !SourceReading.TakesFixes(source, start)
            || Parser.EndOfExpression(source, start) is not { } end)
            return null;

        var text = source.Text[start..end];
        var reader = SourceReading.At(source, start);
        return Read(text) is { } read && read.ToSyntax() == expected.ToSyntax()
            ? (source, start, text, reader, read)
            : null;
    }

    // The fix for changes to the text of a form that starts at an offset of the source.
    private static Fix Made(SourcePosition at, SourceText source, int start,
        System.Collections.Generic.List<(int At, int Length, string Text)> changes, string title, Confidence confidence) =>
        new(title, [.. changes.Select(c => new Edit(PositionOf(at, source.Text, start + c.At), c.Length, c.Text))], confidence);

    /// <summary>
    /// A fix that gives a call of a function an option, or another value for one that it has. Null if the call is not
    /// written as one of that function, as through apply.
    /// </summary>
    public static Fix? Option(List call, string function, string option, string value, string why)
    {
        var name = function[(function.IndexOf('/') + 1)..];
        if (call.First is not Symbol { Name: var written }
            || written != name && !written.EndsWith('/' + name, StringComparison.Ordinal))
            return null;
        var items = call.ToList();
        var at = items.FindIndex(item => item is KeywordValue keyword && keyword.Name == option);
        if (at >= 0 && at + 1 < items.Count) items[at + 1] = new KeywordValue(value);
        else items.AddRange([new KeywordValue(option), new KeywordValue(value)]);
        return Rewrite(call.Position, call, new List(items.ToArray()), $"{why} with :{option} :{value}",
            Confidence.Suggestion);
    }

    private static SExprBase? Read(string text)
    {
        try
        {
            return SourceReading.ReadAll(text) is [var only] ? only : null;
        }
        catch (ParseException)
        {
            return null;
        }
    }

    private static string Made(string text, System.Collections.Generic.List<(int At, int Length, string Text)> changes)
    {
        foreach (var (at, length, with) in changes.OrderByDescending(c => c.At).ThenByDescending(c => c.Length))
            text = string.Concat(text.AsSpan(0, at), with, text.AsSpan(at + length));
        return text;
    }

    private static SourcePosition PositionOf(SourcePosition inSame, string text, int offset)
    {
        var before = text.AsSpan(0, offset);
        return inSame.Moved(before.Count('\n') + 1, offset - before.LastIndexOf('\n'));
    }

    // Where an expression that was read from the text starts and ends.
    private static (int Start, int End)? Where(ILispReader reader, string text, SExprBase expression)
    {
        if (!expression.Position.IsKnown || Fix.OffsetOf(text, expression.Position) is not { } start
            || reader.EndOfExpression(text, start) is not { } end)
            return null;
        return (start, end);
    }

    // What to change in the text for an expression in it to read as another. False if that cannot be told.
    private static bool Changes(
        ILispReader reader, string text, SExprBase from, SExprBase to, System.Collections.Generic.List<(int, int, string)> changes)
    {
        if (from.ToSyntax() == to.ToSyntax()) return true;
        if (Where(reader, text, from) is not var (start, end)) return false;

        if (from is List { Count: 1 } only && only.First.ToSyntax() == to.ToSyntax())
            return Unwrap(reader, text, start, end, changes);

        if (from is not List list || BindingList.Items(to) is not { } wanted || text[start] != '(')
        {
            changes.Add((start, end - start, Write(to, reader)));
            return true;
        }

        // Only the brackets change, so that the layout inside them is kept.
        if (to is VectorValue)
        {
            changes.Add((start, 1, "["));
            changes.Add((end - 1, 1, "]"));
        }

        var (old, made) = (list.ToArray(), wanted.ToArray());
        var spans = old.Select(o => Where(reader, text, o)).ToArray();
        if (spans.Any(s => s is null)) return false;

        // The cheapest way to make the old items into the new: cost[i, j] is for those from i and from j.
        var cost = new int[old.Length + 1, made.Length + 1];
        var step = new (int Old, int New)[old.Length + 1, made.Length + 1];
        for (var i = old.Length; i >= 0; i--)
        for (var j = made.Length; j >= 0; j--)
        {
            if (i == old.Length && j == made.Length) continue;
            var best = int.MaxValue;
            void Try(int taken, int givenBack, int price)
            {
                if (cost[i + taken, j + givenBack] + price >= best) return;
                best = cost[i + taken, j + givenBack] + price;
                step[i, j] = (taken, givenBack);
            }

            if (i < old.Length && j < made.Length)
                Try(1, 1, old[i].ToSyntax() == made[j].ToSyntax() ? 0
                    : old[i] is List { Count: 1 } one && one.First.ToSyntax() == made[j].ToSyntax() ? 1
                    : old[i] is List && made[j] is List ? 4 : 5);
            if (i < old.Length && old[i] is List { Count: > 1 } pair && j + pair.Count <= made.Length
                && pair.Select((item, n) => item.ToSyntax() == made[j + n].ToSyntax()).All(same => same))
                Try(1, pair.Count, 1);
            if (i < old.Length) Try(1, 0, 3);
            if (j < made.Length) Try(0, 1, 4);
            cost[i, j] = best;
        }

        for (int i = 0, j = 0; i < old.Length || j < made.Length;)
        {
            var (taken, given) = step[i, j];
            if (taken == 1 && given == 1)
            {
                if (!Changes(reader, text, old[i], made[j], changes)) return false;
            }
            else if (taken == 1 && given > 1)
            {
                Unwrap(reader, text, spans[i]!.Value.Start, spans[i]!.Value.End, changes);
            }
            else if (taken == 1)
            {
                var (from_, upTo) = spans[i]!.Value;
                changes.Add(Removal(text, from_, upTo));
            }
            else
            {
                var at = i > 0 ? spans[i - 1]!.Value.End : start + 1;
                var added = Write(made[j], reader);
                changes.Add((at, 0, i > 0 ? " " + added : added + " "));
            }

            i += taken;
            j += given;
        }

        return true;
    }

    // Takes off the brackets around an expression, leaving a space where one of them held two words apart.
    private static bool Unwrap(ILispReader reader, string text, int start, int end, System.Collections.Generic.List<(int, int, string)> changes)
    {
        if (text[start] != '(' || text[end - 1] != ')') return false;
        var openSpaced = start == 0 || reader.IsBlank(text[start - 1]) || text[start - 1] == '(';
        var closeSpaced = end == text.Length || reader.IsBlank(text[end]) || text[end] is ')' or '(';
        changes.Add((start, 1, openSpaced ? "" : " "));
        changes.Add((end - 1, 1, closeSpaced ? "" : " "));
        return true;
    }

    // An item is taken out with the space before it, and the line too if that is left empty and holds no comment.
    private static (int, int, string) Removal(string text, int start, int end)
    {
        var next = end;
        while (next < text.Length && text[next] is ' ' or '\t') next++;
        // With more on its line, it is taken from in front of that, which leaves the line indented as it was.
        if (next < text.Length && text[next] is not ('\n' or '\r' or ')' or ']' or ';')) return (start, next - start, "");

        var from = start;
        while (from > 0 && text[from - 1] is ' ' or '\t') from--;
        if (from > 0 && text[from - 1] == '\n')
        {
            var newline = from - 1;
            if (newline > 0 && text[newline - 1] == '\r') newline--;
            var lineStart = text.LastIndexOf('\n', Math.Max(0, newline - 1)) + 1;
            if (!text.AsSpan(lineStart, Math.Max(0, newline - lineStart)).Contains(';'))
            {
                from = newline;
                while (from > 0 && text[from - 1] is ' ' or '\t') from--;
            }
        }
        return (from, end - from, "");
    }
}
