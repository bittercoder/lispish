namespace Lispish;

// Why a type is unknown, for strict mode to say. Worked out only when it is asked, from the same code.
internal sealed partial class Inference
{
    private readonly Dictionary<int, SExprBase> _values = [];

    // A clause to follow "as", such as "x has no declared type".
    public string WhyUnknown(SExprBase code, int depth = 0) => code switch
    {
        Symbol name => WhyName(name, depth),
        List { IsEmpty: false, First: KeywordValue key } read when read.Count == 2 =>
            Unsaid(read[1]) ? WhyUnknown(read[1], depth + 1) : $"nothing says what {key.ToSyntax()} of {Said(read[1])} holds",
        List { IsEmpty: false, First: Symbol head } call => WhyCall(head, call, depth),
        List { IsEmpty: false } => "what is called is only known when it runs",
        _ => $"nothing says what type {Said(code)} is"
    };

    private bool Unsaid(SExprBase code) => TypeOf(code) is not { } found || found.Type.Equals(TypeExpr.Any);

    private string WhyName(Symbol name, int depth)
    {
        if (source.BindingOf(name) is { } at && _values.TryGetValue(at, out var value) && depth < 5 && Unsaid(value))
            return WhyUnknown(value, depth + 1);
        return source.Declared(name) is { } declared && declared.Type.Equals(TypeExpr.Any)
            ? $"{name.Name} is declared Any"
            : $"nothing says what {name.Name} holds";
    }

    private string WhyCall(Symbol head, List call, int depth)
    {
        if (head.Name == "await" && call.Count == 2 && depth < 5 && source.IsLanguage(head))
            return WhyAwaited(call[1], depth);
        if (depth < 5 && head.Name is "and" or "or" && source.IsLanguage(head))
            return call.Rest.Any(p => !Unsaid(p) && !TypeOf(p)!.Type.Equals(new NamedType("Boolean")))
                || call.Rest.FirstOrDefault(Unsaid) is not { } part
                    ? $"{head.Name} is only typed where every part is a Boolean"
                    : WhyUnknown(part, depth + 1);
        // A member of what nothing is known of is unknown for the reason that the value is.
        if (depth < 5 && Target(head, call) is { } target && Unsaid(target))
            return WhyUnknown(target, depth + 1);
        if (depth < 5 && source.IsLanguage(head) && Results(head.Name, call) is { } results)
            return results.FirstOrDefault(Unsaid) is { } unknown
                ? WhyUnknown(unknown, depth + 1)
                : $"the branches of {head.Name} give more types than an (or ...) is worked out for";
        // What a library function returns may follow from what it is given.
        if (depth < 5 && source.CalleeOf(head) is Callable.Library && call.Rest.FirstOrDefault(Unsaid) is { } argument)
            return WhyUnknown(argument, depth + 1);
        return source.CalleeOf(head) switch
        {
            Callable.Program { Closure: { IsAsync: true } } =>
                $"{head.Name} is async, so this call gives a task, and await gives its result",
            Callable.Program { Closure.Returns: null } =>
                $"{head.Name} has no :returns, and its result can't be worked out",
            Callable.Program { Closure: { Returns: { } returns } } when returns.Type.Equals(TypeExpr.Any) =>
                $"{head.Name} returns Any",
            Callable.Program => $"what {head.Name} returns depends on what it is given",
            _ when head.Name.AsSpan().IndexOfAny('.', ':') >= 0 => $"nothing says what .NET gives for {head.Name}",
            _ when source.BindingOf(head) is not null && source.ResultOf(head) is null =>
                $"what {head.Name} gives is only known when it runs",
            _ when source.IsMacro(head) => $"nothing says what the macro {head.Name} gives",
            _ => $"{head.Name} does not say what it returns"
        };
    }

    // The value that a member is called on, where the call is of one: (.Name x), (?. x Name) and x.Name.
    private SExprBase? Target(Symbol head, List call)
    {
        var name = head.Name;
        if ((name.StartsWith('.') || name == "?.") && call.Count > 1) return call[1];
        var dot = name.IndexOf('.');
        if (dot <= 0 || name.Contains(':')) return null;
        var root = new Symbol(name[..dot].TrimEnd('?')) { Position = head.Position };
        return source.BindingOf(root) is null ? null : root;
    }

    private string WhyAwaited(SExprBase task, int depth)
    {
        if (task is not List { IsEmpty: false, First: Symbol head } made) return WhyUnknown(task, depth + 1);
        if (CalledServer(made) is var (server, _)) return $"nothing says what {server.Name} replies with here";
        return source.CalleeOf(head) is Callable.Program { Closure: { IsAsync: true } }
            ? $"what awaiting {head.Name} gives can't be worked out"
            : WhyUnknown(task, depth + 1);
    }

    // The parts of a form that it can give as its own value.
    internal static IEnumerable<SExprBase>? Results(string head, List call)
    {
        var parts = call.ToArray();
        return head switch
        {
            "if" or "if-let" or "if-some" => parts.Skip(2),
            "when" or "unless" or "when-let" or "do" or "let" or "loop" or "using" or "dosync" or "check-on-error" =>
                parts.Length > 1 ? [parts[^1]] : [],
            "cond" => parts.Where((_, i) => i > 0 && i % 2 == 0),
            "case" => parts.Where((_, i) => IsCaseResult(i, parts.Length)),
            "match" => MatchClauses(call).Select(c => c.Result),
            "??" => parts.Skip(1),
            "try" => TryResults(parts).OfType<SExprBase>(),
            "->" or "->>" when parts.Length > 1 => [Threaded(parts, last: head == "->>")],
            _ => null
        };
    }
}
