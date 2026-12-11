namespace Lispish;

/// <summary>What could be typed at the cursor: any of the items, in place of the text from Start to the cursor.</summary>
public sealed record Completions(int Start, IReadOnlyList<string> Items)
{
    public static Completions None { get; } = new(0, []);
}

/// <summary>Suggests how to finish the name being typed, in source that may well be unfinished.</summary>
public sealed class Completer(Evaluator evaluator)
{
    private static readonly string[] ReplCommands = ["clear", "exit", "more", "quit"];

    public Completions Complete(string text, int cursor)
    {
        var start = cursor;
        while (start > 0 && !Highlighter.IsDelimiter(text[start - 1])) start--;

        // Keywords, numbers and characters are not names.
        if (start == cursor || text[start] is ':' or '#' || char.IsAsciiDigit(text[start])) return Completions.None;
        if (Highlighter.Classify(text[..cursor])[cursor - 1] is Style.Text or Style.Comment) return Completions.None;

        var token = text[start..cursor];
        var dot = token.LastIndexOf('.');
        if (dot >= 0) return Matching(start + dot + 1, token[(dot + 1)..], DotNet.Children(token[..dot]));

        // A REPL command is only recognised when it is the whole line.
        var names = text[..start].Trim() == "("
            ? evaluator.GlobalNames().Concat(ReplCommands)
            : evaluator.GlobalNames();
        names = names.Concat(DotNet.Children(""));
        return Matching(start, token, names);
    }

    // The names that begin with what has been typed. There is nothing to add if the only one has been typed in full.
    private static Completions Matching(int start, string typed, IEnumerable<string> names)
    {
        string[] items =
        [
            .. names
                .Where(n => n.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .Order(StringComparer.Ordinal)
        ];
        return items is [var only] && only == typed || items.Length == 0 ? Completions.None : new(start, items);
    }
}
