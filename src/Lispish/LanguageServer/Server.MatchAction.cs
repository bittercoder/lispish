namespace Lispish.LanguageServer;

// A rewrite of a name, whose type is one of several cases, as a match with a clause for each.
internal sealed partial class Server
{
    private IEnumerable<Refactoring> WriteMatch(string uri, string text, int start, int end)
    {
        if (_workspace.Find(uri) is not { } file || ResolverOf(uri, text) is not { } resolver) yield break;
        var index = new TextIndex(text);
        if (index.TokenAt(start) is not var (from, to) || end > to) yield break;
        // A name where its value is read: not where it is bound or called, and not what is matched already.
        if (!resolver.Uses.Any(u => u is { Kind: UseKind.Code, IsDeclaration: false } && u.Range.Start == from)) yield break;
        var before = text[..from].TrimEnd();
        if (before.EndsWith('(') || before.EndsWith("(match", StringComparison.Ordinal)
            || before.EndsWith("(set!", StringComparison.Ordinal)) yield break;

        var patterns = new System.Collections.Generic.List<string>();
        Ask(file, text, (context, lists) =>
        {
            if (Written(lists.Forms, from, index) is not Symbol name) return null;
            context.Need(name);
            if (context.Inference.TypeOf(name)?.Type is not { } type) return null;
            // match asks for every case of a union, though the value is known to be only one.
            // Each member of a union is asked for apart, as one that is nil, or nothing, is a case like any other.
            var wide = SumTypes.Widened(type);
            var members = wide is UnionType union ? union.Choices : [wide];
            var found = members.Select(m => PatternsFor(file, m)).ToList();
            if (found.All(f => f.Count > 0)) patterns.AddRange(found.SelectMany(f => f).Distinct());
            return null;
        });
        if (patterns.Count < 2) yield break;

        var column = index.PositionOf(from).Character;
        var clauses = string.Concat(patterns.Select(p => $"\n{new string(' ', column + 2)}{p} nil"));
        yield return new Refactoring($"Write a match on {text[from..to]}", "refactor.rewrite",
            [(from, to, $"(match {text[from..to]}{clauses})")]);
    }

    // The patterns that between them fit every value of a type, or none where it has no cases to name.
    private IReadOnlyList<string> PatternsFor(FileInfo file, TypeExpr type)
    {
        if (type.Equals(TypeExpr.Nil)) return ["nil"];
        if (type is not ValuesType
            && TypeDefs.Of(type) is not { Definition.Kind: TypeDefKind.Sum or TypeDefKind.Choice or TypeDefKind.Record }) return [];
        var missing = MatchCoverage.Missing([], CoverType.Of(type));
        // A case of a module that is required by an alias is not written by its name alone, so nothing is offered.
        return missing.All(m => m.Writable && m.Pattern != "_"
                && (m.Ctor is not { Kind: CoverKind.Sum or CoverKind.Record } named || Writable(file, named.Name)))
            ? [.. missing.Select(m => m.Pattern)]
            : [];
    }
}
