namespace Lispish.LanguageServer;

// A function written from a call of a name that nothing defines.
internal sealed partial class Server
{
    private IEnumerable<Refactoring> WriteFunction(
        string uri, string text, int start, int end, IReadOnlyList<Finding> findings)
    {
        if (findings.FirstOrDefault(f => f.Code == "undefined-symbol" && start <= f.Range.End && end >= f.Range.Start)
                is not { Range: var (from, to) }
            || _workspace.Find(uri) is not { } file) yield break;
        var name = text[from..to];
        var open = text[..from].TrimEnd().Length - 1;
        // A dotted, qualified or keyword-like name is something else that is not there.
        if (open < 0 || text[open] != '(' || name.AsSpan().IndexOfAny('.', ':', '/') >= 0) yield break;
        var syntax = Syntax.Of(text);
        if (syntax.Top.FirstOrDefault(n => n.Start <= open && open < n.End) is not { } top) yield break;
        // A step of a threading form is not written with everything that it is given.
        if (CompletionScope.Around(syntax, open).Any(n => n.Start < open && n.Head is { } head
                && text[head.Start..head.End] is var around && (around.Contains("->") || around is "doto" or "..")
                && n.Children.Skip(2).Any(c => c.Start == open))) yield break;

        var index = new TextIndex(text);
        string? parameters = null;
        Ask(file, text, (context, lists) =>
        {
            if (Written(lists.Forms, open, index) is not List call) return null;
            context.Need(call);
            parameters = ParametersFor(context, [.. call.Rest], n => Writable(file, n));
            return null;
        });
        if (parameters is null) yield break;

        // Above the comments that go with the form that calls it.
        var line = index.PositionOf(top.Start).Line;
        while (line > 0 && text[index.Offset(line - 1, 0)..].TrimStart(' ', '\t').StartsWith(';')) line--;
        var at = index.Offset(line, 0);
        yield return new Refactoring($"Write the function {name}", "quickfix",
            [(at, at, $"(defn {name} [{parameters}]\n  nil)\n\n")]);
    }

    private static string ParametersFor(
        CheckContext context, IReadOnlyList<SExprBase> arguments, Func<string, bool> writable)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var positional = new System.Collections.Generic.List<string>();
        var keys = new System.Collections.Generic.List<string>();
        var spare = 'a';

        string Named(string? wanted, SExprBase value)
        {
            var name = wanted;
            while (name is null || !taken.Add(name))
                name = wanted is null ? (spare++).ToString() : wanted += "2";
            var type = context.Inference.TypeOf(value)?.Type is { } found ? SumTypes.Widened(found) : null;
            return type is null || type.Equals(TypeExpr.Any) || type.Equals(TypeExpr.Nil) || type is FunctionType
                || Unify.HasVariables(type) || type.ToString().Contains("Any", StringComparison.Ordinal)
                || !NamesIn(type).All(n => writable(n.Name))
                ? name
                : $"({name} :type {type})";
        }

        static string? NameOf(SExprBase value) =>
            value is Symbol { Name: var written } && written.AsSpan().IndexOfAny(".:/&") < 0 ? written : null;

        // Only the pairs that end a call are taken by &key, and their names are the call's to choose.
        var first = arguments.Count;
        while (first >= 2 && arguments[first - 2] is KeywordValue) first -= 2;
        var named = arguments.Skip(first).Chunk(2).Select(p => (((KeywordValue)p[0]).Name, Value: p[1])).ToList();
        foreach (var (key, value) in named) keys.Add(Named(key, value));
        foreach (var argument in arguments.Take(first)) positional.Add(Named(NameOf(argument), argument));

        if (keys.Count > 0) positional.AddRange(["&key", .. keys]);
        return string.Join(' ', positional);
    }
}
