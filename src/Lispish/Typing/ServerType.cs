namespace Lispish;

// A call clause of a server, with the type that it says it replies with, or null where it says nothing.
internal sealed record ReplyClause(SExprBase Pattern, bool Guarded, TypeExpr? Replies, List Written)
{
    // The call clauses of a (defserver name clause...) as it is written. A type that cannot be read says nothing here, as
    // the check of the form says what is wrong with it.
    public static IReadOnlyList<ReplyClause> In(List server, Func<Symbol, TypeExpr> named, Func<string, Constraint?> constraints)
    {
        var found = new System.Collections.Generic.List<ReplyClause>();
        foreach (var clause in server.Skip(2).OfType<List>())
        {
            if (clause is not { Count: >= 3, First: Symbol { Name: "call" } }) continue;
            var typed = clause.Count > 4 && clause[3] is KeywordValue { Name: "returns" };
            var after = typed ? 5 : 3;
            TypeExpr? replies = null;
            if (typed)
                try
                {
                    replies = TypeSyntax.Read(clause[4], named, constraints, _ => { });
                }
                catch (EvalException)
                {
                }

            found.Add(new(clause[1], clause.Count > after && clause[after] is KeywordValue { Name: "when" }, replies, clause));
        }

        return found;
    }

    // The values that the clause is written to reply with.
    public static IEnumerable<SExprBase> Replied(SExprBase code)
    {
        if (code is not List { IsEmpty: false, First: var first } list || first is Symbol { Name: "quote" }) yield break;
        switch (first)
        {
            case Symbol { Name: "reply" } when list.Count == 3:
                yield return list[1];
                break;
            case Symbol { Name: "stop-server" } when list.Count == 4:
                yield return list[2];
                break;
            default:
                foreach (var part in list)
                foreach (var found in Replied(part))
                    yield return found;
                break;
        }
    }
}

// One defserver. One that ran is a value that its function and the pids of its processes share, so that a server that is
// defined again is another server. One that was only read is told apart by name and module. Read gives the call clauses,
// which a check of later code needs of either.
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record ServerDefinition(string Name, string Module = "", Func<IReadOnlyList<ReplyClause>>? Read = null,
    bool Ran = false)
    : AtomBase
{
    private readonly Lazy<IReadOnlyList<ReplyClause>> _calls = new(Read ?? (static () => []));

    public IReadOnlyList<ReplyClause> Calls => _calls.Value;

    public bool IsSame(ServerDefinition other) => ReferenceEquals(this, other)
        || !(Ran && other.Ran) && Name == other.Name && !TypeExpr.OfTwoModules(Module, other.Module);

    public bool Equals(ServerDefinition? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    public override string ToSyntax() => $"#<server {Name}>";

    internal override string KindName => "Server";
}

// The argument of (Pid name): which server a process runs. It is no type of a value.
internal sealed class ServerType(ServerDefinition definition) : TypeExpr
{
    public ServerDefinition Definition { get; } = definition;

    private protected override string Spelled() => Definition.Name;

    private protected override bool SameParts(TypeExpr other) =>
        other is ServerType server && Definition.IsSame(server.Definition);

    private protected override int Hash() => Definition.Name.GetHashCode(StringComparison.Ordinal);
}
