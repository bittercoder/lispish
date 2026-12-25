using P = Lispish.CoreFormParts;

namespace Lispish;

// (raise-error message option...) raises an error with the parts of a diagnostic. One that blames a parameter is shown
// at what the caller wrote for that argument, which the function's scope remembers, so a call that succeeds does
// nothing more for it. check-arg, in lib/core, names the usual requirement.
public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> RaisingForms => new()
    {
        ["raise-error"] = new("(raise-error message [:title text] [:blame parameter] [:expected text] [:actual value] [:explanation text] [:label text] [:hint text] [:exception exception] [:fix code] [:fixes codes] [:fix-title text] [:confidence level])", "Raises an error with the parts of a diagnostic. One that blames a parameter is shown at what the caller wrote for it.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalRaiseError(form, context.KernelScope)), Parts = [P.Value("message"), P.Option(":blame"), P.Value("[option...]")], Arity = new(1, int.MaxValue, "message") },
        ["check-on-error"] = new("(check-on-error parameter test expected expression)", "Gives the value of the expression. If that fails and the test is false, the argument is blamed instead.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalCheckOnError(form, context.KernelScope)), Parts = [FormPart.Data("parameter"), FormPart.Code("test"), FormPart.Code("expected text"), FormPart.Code("expression")], Waiting = Waiting.CheckOnError }
    };

    private const string RaiseUsage =
        "raise-error expects (raise-error message [:title text] [:blame parameter] [:expected text] [:actual value] " +
        "[:explanation text] [:label text] [:hint text] [:exception exception] [:fix code] [:fixes codes] [:fix-title text] " +
        "[:confidence level] [:item index])";

    /// <summary>
    /// Told of each raise-error, check-on-error and throw as it raises, with the form and the error. The tests of error
    /// messages use it to see which raises in the libraries they reach.
    /// </summary>
    internal Action<List, EvalException>? Raising { get; set; }

    internal EvalException Observed(List form, EvalException error)
    {
        Raising?.Invoke(form, error);
        return error;
    }

    private SExprBase EvalRaiseError(List form, Environment env)
    {
        if (form.Count % 2 != 0) throw new EvalException(RaiseUsage, form.Position);

        var raised = new Raised { Message = TextOf(Eval(form[1], env)) };
        for (var i = 2; i < form.Count; i += 2)
        {
            var option = (form[i] as KeywordValue)?.Name;
            if (option == "blame")
            {
                raised = Blamed(raised, form[i + 1], env);
                continue;
            }

            var value = Eval(form[i + 1], env);
            raised = option switch
            {
                "title" => raised with { Title = TextOf(value) },
                "expected" => raised with { Expected = TextOf(value) },
                "actual" => raised with { Actual = value },
                "explanation" => raised with { Explanation = value },
                "label" => raised with { Label = TextOf(value) },
                "hint" => raised with { Hint = TextOf(value) },
                "exception" => value is DotNetObject { Value: Exception exception }
                    ? raised with { Exception = exception }
                    : throw new EvalException(
                        $"raise-error: :exception expects an exception, got {value.ToSyntax()}", form[i + 1].Position),
                "fix" => value is NilValue ? raised : raised with { Fixes = [CodeFrom(value, form[i + 1].Position)] },
                "fixes" => value is NilValue ? raised
                    : raised with { Fixes = [.. ListOfCode(value, form[i + 1].Position)] },
                "fix-title" => raised with { FixTitle = TextOf(value) },
                "item" => value switch
                {
                    NilValue => raised,
                    IntValue { Value: >= 0 and <= int.MaxValue } index => raised with { Item = (int)index.Value },
                    _ => throw BadOption($"raise-error: :item counts from 0, got {value.ToSyntax()}",
                        form[i + 1].Position, "this is not the number of an argument",
                        "Give which of the rest arguments is wrong, as in :item 0.")
                },
                "confidence" => raised with
                {
                    Confidence = (value as KeywordValue)?.Name switch
                    {
                        "certain" => Confidence.Certain,
                        "likely" => Confidence.Likely,
                        "suggestion" => Confidence.Suggestion,
                        _ => throw BadOption("raise-error: :confidence is :certain, :likely or :suggestion",
                            form[i + 1].Position, "this is none of them", "Leave :confidence out for :likely.")
                    }
                },
                _ => throw new EvalException(RaiseUsage, form[i].Position)
            };
        }

        if (raised.Fixes.Count > 0 && raised.Scope is null)
            throw BadOption("raise-error: :fix replaces the argument that :blame names, so it needs :blame",
                form.Position, "this has a :fix and no :blame",
                "Add :blame with the parameter to replace, or say what to do in :hint.");

        throw Observed(form, raised.Error(form.Position));

        static string CodeFrom(SExprBase value, SourcePosition at)
        {
            var code = value is StringValue text ? text.Value : value.ToSyntax();
            try
            {
                if (Parser.ParseAll(code).Count == 1) return code;
            }
            catch (ParseException)
            {
            }

            throw BadOption($"raise-error: :fix expects one expression of code, got {value.ToSyntax()}", at,
                "this does not read as code", "Write the code that should replace the argument, as in :fix \"10\".");
        }

        static IEnumerable<string> ListOfCode(SExprBase value, SourcePosition at)
        {
            if (value is IEnumerable<SExprBase> codes) return codes.Select(code => CodeFrom(code, at));
            throw BadOption($"raise-error: :fixes expects a list of code, got {value.ToSyntax()}", at,
                "this is not a list", "Give each piece of code as a string, as in :fixes (list \"1\" \"2\").");
        }

        static string? TextOf(SExprBase value) => value switch
        {
            NilValue => null,
            StringValue text => text.Value,
            _ => value.ToSyntax()
        };
    }

    private static EvalException BadOption(string message, SourcePosition at, string label, string hint) =>
        new(message, at)
        {
            Explain = _ => new Diagnostic("Bad raise-error option")
            {
                Primary = new Label(default, label),
                Text = message,
                Hint = hint
            }
        };

    // The parameter is looked for in the functions around the code, so that an inner function can blame it too.
    private static Raised Blamed(Raised raised, SExprBase written, Environment env)
    {
        if (written is Symbol { Package: null } name)
            for (var scope = env; scope is not null; scope = scope.Parent)
                if ((scope.Closure is { } closure && closure.Parameters.Contains(name.Name)
                        || scope.Expanding is { } expanding && NamesIn(expanding.Macro.Parameters).Contains(name.Name))
                    && scope.TryLookup(name.Name, out var value))
                    return raised with { Scope = scope, Parameter = name.Name, Value = value };

        throw BadOption(
            $"raise-error: :blame names a parameter of a function or macro around it, and {written.ToSyntax()} is not one",
            written.Position, "this is not such a parameter", "Name one of the parameters, as they are written there.");
    }

    // (check-on-error parameter test expected expression) gives the expression's value. If that fails and the test is
    // false, the argument is blamed instead, unless .NET threw an exception. The test is only evaluated after a
    // failure, and try costs more than this where nothing fails.
    private SExprBase EvalCheckOnError(List form, Environment env)
    {
        if (form.Count != 5)
            throw new EvalException(
                "check-on-error expects (check-on-error parameter test expected expression)", form.Position);
        try
        {
            return Eval(form[4], env);
        }
        // An error that .NET threw is left as it is, to be caught by its type.
        catch (EvalException e) when (e.InnerException is null)
        {
            if (IsTruthy(Eval(form[2], env))) throw;
            return BlameArgument(form, Eval(form[3], env), env);
        }
    }

    // What check-on-error raises once its test has failed too. It throws here rather than in the catch, so that the
    // stack says where.
    private SExprBase BlameArgument(List form, SExprBase expected, Environment env) =>
        throw Observed(form, Blamed(new Raised { Expected = (expected as StringValue)?.Value }, form[1], env).Error(form.Position));
}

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
        : Scope.Closure! is { IsVariadic: true } closure && Parameter == closure.Parameters[^1];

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

        // A rest parameter is one expression only if it took one argument.
        var rest = closure.IsVariadic && index == closure.Parameters.Length - 1;
        var at = index + 1 + (rest ? Item ?? 0 : 0);
        var one = index < closure.Required + closure.OptionalCount
            || (rest && (Item is not null || call?.Count == index + 2));
        var written = one && call is not null && at < call.Count ? call[at].Position : default;
        return written.IsKnown && written != calledAt ? (written, true) : (calledAt, false);
    }
}
