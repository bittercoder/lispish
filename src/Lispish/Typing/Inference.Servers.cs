namespace Lispish;

// What spawn of a server and a call of one give.
internal sealed partial class Inference
{
    private enum Fit
    {
        Never,
        May,
        Always
    }

    private Inferred? Spawned(Symbol head, SExprBase[] arguments) =>
        head.Name is "spawn" or "spawn-link" && arguments is [Symbol function, ..] && source.IsLanguage(head)
        && source.ServerOf(function) is { } server
            ? new(new NamedType("Pid", new ServerType(server)), $"{function.Name} is a server")
            : null;

    // What the task of a (call server request) of a known server gives, or null.
    private Inferred? Replied(List code) =>
        CalledServer(code) is var (server, clauses) && clauses.All(c => c.Replies is not null) && clauses.Count > 0
            ? new(TypeSubstitution.Union([.. clauses.Select(c => c.Replies!)]),
                $"{server.Name} replies {Unify.Show(TypeSubstitution.Union([.. clauses.Select(c => c.Replies!)]))} to this")
            : null;

    // The server that a call is of, and the clauses of it that the request may reach; null where it is no call of one.
    public (ServerDefinition Server, IReadOnlyList<ReplyClause> Clauses)? CalledServer(List code)
    {
        if (code is not { Count: 3 or 4, First: Symbol { Name: "call" } head } || !source.IsLanguage(head)
            || TypeOf(code[1]) is not { } target
            || TypeSubstitution.WithoutNil(target.Type) is not NamedType { Name: "Pid", Arguments: [ServerType { Definition: var server }] })
            return null;

        var reached = new List<ReplyClause>();
        foreach (var clause in server.Calls)
        {
            var fit = Takes(clause.Pattern, code[2]);
            if (fit == Fit.Never) continue;
            reached.Add(clause);
            if (fit == Fit.Always && !clause.Guarded) break;
        }

        return (server, reached);
    }

    // Whether a pattern of match takes what a request written this way gives. May is said wherever it cannot be told.
    private Fit Takes(SExprBase pattern, SExprBase request)
    {
        if (pattern is Symbol) return Fit.Always;
        var items = SequenceWritten(request);
        if (LiteralName(pattern) is { } wanted)
        {
            if (LiteralName(request) is { } given)
                return pattern.Equals(request) ? Fit.Always
                    : Unify.IsNumber(wanted) && Unify.IsNumber(given) ? Fit.May
                    : Fit.Never;
            return items is not null || TypeOf(request) is { } found && Relations.Never(found.Type, new NamedType(wanted))
                ? Fit.Never
                : Fit.May;
        }

        var parts = pattern switch
        {
            VectorValue vector => [.. vector.Items],
            List { IsEmpty: false, First: Symbol { Name: "list" } } listed => listed.Rest.ToArray(),
            _ => null
        };
        if (parts is null) return Fit.May;
        if (LiteralName(request) is not null || request is NilValue) return Fit.Never;
        // A key that says how to bind the whole is no item.
        if (items is null || parts.Any(p => p is KeywordValue { Name: "as" })) return Fit.May;

        var rest = Array.FindIndex(parts, p => p is Symbol { Name: "&" });
        var taken = rest < 0 ? parts.Length : rest;
        if (rest < 0 ? items.Length != taken : items.Length < taken) return Fit.Never;
        var least = Fit.Always;
        for (var i = 0; i < taken; i++)
        {
            var fit = Takes(parts[i], items[i]);
            if (fit < least) least = fit;
        }

        // What follows & takes what is left, which may be refused unless it is only given a name.
        var takesAnyRest = rest < 0 || parts.Skip(rest + 1).All(p => p is Symbol);
        return takesAnyRest || least < Fit.May ? least : Fit.May;
    }

    // The items of a list or vector that is written out, or null.
    private static SExprBase[]? SequenceWritten(SExprBase code) => code switch
    {
        VectorValue vector => [.. vector.Items],
        List { IsEmpty: false, First: Symbol { Name: "list" or "vector" } } made => made.Rest.ToArray(),
        _ => null
    };
}
