namespace Lispish;

// What a raise-error was given.
internal sealed record Raised
{
    public string? Message { get; init; }
    public string? Title { get; init; }
    public string? Expected { get; init; }
    public SExprBase? Actual { get; init; }
    public string? Label { get; init; }

    /// <summary>The paragraph to show in place of the message, or nil for none.</summary>
    public SExprBase? Explanation { get; init; }
    public string? Hint { get; init; }
    public Exception? Exception { get; init; }

    /// <summary>Code to offer in place of the argument that is blamed.</summary>
    public IReadOnlyList<string> Fixes { get; init; } = [];

    public string? FixTitle { get; init; }
    public Confidence Confidence { get; init; } = Confidence.Likely;

    /// <summary>The scope of the call whose argument is blamed.</summary>
    public Environment? Scope { get; init; }

    public string? Parameter { get; init; }
    public SExprBase? Value { get; init; }

    /// <summary>Which of the arguments that a rest parameter took is at fault.</summary>
    public int? Item { get; init; }

    // Where the raise-error is, for an error that blames nothing.
    public EvalException Error(SourcePosition raisedAt)
    {
        var (at, mapped) = (raisedAt, false);
        var value = Value;
        if (Scope is not null)
        {
            (at, mapped) = Written();
            // What was written for a rest parameter that took one argument is that argument, not the list it is in.
            if (IsRest && value is List list && (Item ?? (mapped && list.Count == 1 ? 0 : null)) is { } item
                && item < list.Count)
                value = list.Skip(item).First();
        }

        var function = Scope?.Closure?.Name ?? Scope?.Expanding?.Macro.Name;
        var sort = Scope?.Expanding is null ? "function" : "macro";
        var said = Message ?? Exception?.Message;
        var detail = said ?? (function is null ? "" : $"{function}: ") + ((Expected, value) switch
        {
            ({ } expected, { } got) => $"expected {expected}, got {Blame.Shown(got)}",
            ({ } expected, _) => $"expected {expected}",
            (_, { } got) => $"bad argument {Parameter}: {Blame.Shown(got)}",
            _ => "error"
        });
        var blames = Scope is not null;
        var title = Title ?? (blames || Expected is not null ? "Bad argument" : detail);
        var actual = Actual ?? value;

        return new EvalException(detail, at, Exception)
        {
            Deliberate = Scope is null,
            CallAt = Scope?.CalledAt ?? default,
            Within = at.IsKnown ? null : Scope,
            Explain = _ => new Diagnostic(title)
            {
                Primary = new Label(default, Label ?? (mapped ? $"this is {Blame.Describe(value!)}" : null)),
                Text = Explanation switch
                {
                    null => said is not null && said != title ? said : null,
                    NilValue => null,
                    StringValue text => text.Value,
                    var other => other.ToSyntax()
                },
                Expected = Expected,
                ExpectedIntro = !blames ? "Expected:"
                    : $"{(function is null ? "This" : $"The {function}")} {sort} expects this argument to be:",
                Actual = actual is null ? null : Blame.Shown(actual),
                ActualIntro = !blames ? "But found:"
                    : Expected is null ? mapped ? "This argument has this value:" : "It was given this value:"
                    : mapped ? "But this argument has this value:" : "But it was given this value:",
                Hint = Hint,
                // Only the argument's own expression can be replaced.
                Fixes = mapped ? FixesAt(at) : []
            }
        };
    }

    private IReadOnlyList<Fix> FixesAt(SourcePosition at) =>
    [
        .. Fixes.Select(code => Fix.Replace(at, code, Fixes.Count == 1 ? FixTitle : null,
            Fixes.Count == 1 ? Confidence : Confidence.Suggestion)).OfType<Fix>()
    ];

    private bool IsRest => Scope!.Expanding is { } expanding
        ? expanding.Macro.Parameters is { Count: >= 2 } all && all.Last() is Symbol last && last.Name == Parameter
          && all.Skip(all.Count - 2).First() is Symbol { Name: "&" }
        : Scope.Closure! is { IsVariadic: true } closure && Parameter == closure.Parameters[closure.Required + closure.OptionalCount];

    // Where the argument for the blamed parameter was written, or else where the call was.
    private (SourcePosition At, bool Mapped) Written()
    {
        // A macro is given the code itself, which says where it was written.
        if (Scope!.Expanding is var (_, macroCall))
        {
            var code = Value is List many && IsRest && (Item ?? (many.Count == 1 ? 0 : null)) is { } n && n < many.Count
                ? many.Skip(n).First()
                : IsRest ? null : Value;
            return code is { Position.IsKnown: true } && code.Position != macroCall.Position
                ? (code.Position, true)
                : (macroCall.Position, false);
        }

        var (closure, call, calledAt) = (Scope!.Closure!, Scope.Call, Scope.CalledAt);
        var index = closure.Parameters.IndexOf(Parameter!);

        // A named parameter was written after its keyword, wherever that was.
        if (index >= closure.Parameters.Length - closure.KeyCount)
        {
            var value = call?.Rest.SkipWhile(item => item is not KeywordValue k || k.Name != Parameter).Skip(1).FirstOrDefault();
            return value is { Position.IsKnown: true } && value.Position != calledAt ? (value.Position, true) : (calledAt, false);
        }

        // A rest parameter is one expression only if it took one argument.
        var rest = closure.IsVariadic && index == closure.Required + closure.OptionalCount;
        var at = index + 1 + (rest ? Item ?? 0 : 0);
        var one = index < closure.Required + closure.OptionalCount
            || (rest && (Item is not null || call?.Count == index + 2));
        var written = one && call is not null && at < call.Count ? call[at].Position : default;
        return written.IsKnown && written != calledAt ? (written, true) : (calledAt, false);
    }
}
