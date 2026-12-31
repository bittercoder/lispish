namespace Lispish;

// Completing the columns of a frame where a verb of lispish.frames names one, from what is worked out of the frame.
public sealed partial class Completer
{
    private Completions? FrameColumns(string text, int start, int cursor)
    {
        if (start >= cursor || text[start] != ':') return null;
        var around = CompletionScope.Around(Read(text), cursor).Where(n => n.IsContainer).ToList();
        var required = RequiredLibraries.In(text);
        string Word(Node node) => text[node.Start..Math.Min(node.End, text.Length)];

        for (var i = around.Count - 1; i >= 0; i--)
        {
            var call = around[i];
            if (call is not { Kind: NodeKind.List, Head: { } head } || VerbNamed(Word(head), required) is not { } verb)
                continue;

            var thread = i > 0 && around[i - 1] is { Kind: NodeKind.List, Head: { } arrow } outer && Word(arrow) == "->"
                         && outer.Children.IndexOf(call) >= 2
                ? outer
                : null;
            if (!NamesColumn(text, call, verb, thread is null ? 2 : 1, start)) return null;

            string frame;
            int at;
            if (thread is null)
            {
                if (call.Children.Count < 2 || call.Children[1].End >= start) continue;
                (frame, at) = (Word(call.Children[1]), call.Start);
            }
            else (frame, at) = (text[thread.Start..call.Start] + ")", thread.Start);

            var (closed, offset) = Closed(text, at, cursor, $"(do {frame})");
            var server = LanguageServer.Server.ForCheck(() => evaluator, session: evaluator.GlobalScope);
            if (FrameSchema.Of(server.TypeAt(closed, offset)?.Type) is not { } columns) return null;

            var typed = text[start..cursor];
            var written = verb is "select" or "drop" or "distinct" or "drop-missing"
                ? call.Children.Where(c => c.Start != start).Select(Word).ToHashSet()
                : [];
            var offered = columns.Entries
                .Where(e => (":" + e.Key).StartsWith(typed, StringComparison.Ordinal) && !written.Contains(":" + e.Key))
                .ToList();
            return new Completions(start, [.. offered.Select(e => ":" + e.Key)], [.. offered.Select(e => e.Type.ToString())],
                [.. offered.Select(_ => "keyword")], Exclusive: true);
        }

        return null;
    }

    // The function of lispish.frames that a word calls, by its own name, as the text or else the session has it.
    private string? VerbNamed(string word, IReadOnlyDictionary<string, RequiredLibraries.Export> required)
    {
        if (required.TryGetValue(word, out var export))
            return export.From != "lispish/frames.lsp" ? null : word[(word.IndexOf('/') + 1)..];
        return evaluator.LibraryNameIn(evaluator.GlobalScope, word) is { } full
               && full.StartsWith("lispish.frames/", StringComparison.Ordinal)
            ? full["lispish.frames/".Length..]
            : null;
    }

    // Whether a keyword written at a place in a call of a verb is a column, and not a new name or an option.
    private static bool NamesColumn(string text, Node call, string verb, int first, int start)
    {
        var at = call.Children.FindIndex(c => c.Start <= start && start <= c.End);
        if (at < 0) at = call.Children.Count(c => c.End < start);
        var direct = at >= call.Children.Count || call.Children[at].Start == start;
        var before = at > 0 && at <= call.Children.Count
            ? text[call.Children[at - 1].Start..call.Children[at - 1].End]
            : "";
        if (at < first) return false;
        var place = at - first;
        return verb switch
        {
            "where" or "sort-by" or "select" or "drop" or "distinct" or "drop-missing" or "group-by" or "column"
                or "pivot-longer" => true,
            "with" or "agg" => place % 2 == 1 || !direct,
            "rename" or "fill-missing" => place % 2 == 0,
            "cell" => place == 1,
            "join" => before == ":on",
            "pivot-wider" => before is ":names-from" or ":values-from",
            "bar" or "line" or "scatter" => before is ":x" or ":y" or ":series",
            "histogram" => place == 0 || before is ":x",
            _ => false
        };
    }
}
