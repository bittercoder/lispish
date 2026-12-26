namespace Lispish;

// A call with the wrong number of arguments is shown with what the function takes, and where that was written. The
// diagnostic is only made when the error is shown.
public sealed partial class Evaluator
{
    // What takes the arguments, as "The function add", and how, as "(add a b)".
    private sealed record Takes(
        string Subject, string Written, int Required, bool Variadic, SourcePosition DefinedAt, string Name)
    {
        /// <summary>How many arguments more than the required ones are taken without a rest parameter.</summary>
        public int Optional { get; init; }
    }

    private static EvalException WrongArity(string message, SourcePosition at, Takes signature, int given) =>
        new(message, at)
        {
            Explain = where => NamedInPairs(signature.Written, where) is var (call, corrected)
                ? Corrected(ExplainArity(signature, given), where.Moved(call.Position.Line, call.Position.Column),
                    call, corrected, Confidence.Likely, ByPositionTitle, ByPosition)
                : ExplainArity(signature, given)
        };

    private static Diagnostic ExplainArity(Takes signature, int given)
    {
        var (subject, written, required, variadic, definedAt, name) = signature;
        var most = variadic ? int.MaxValue : required + signature.Optional;
        return new Diagnostic("Wrong number of arguments")
        {
            Primary = new Label(default, $"{Arguments(given)} given"),
            Secondary = definedAt.IsKnown ? [new Label(definedAt, $"{name} is defined here")] : [],
            ExpectedIntro = $"{subject} takes {CountOfArguments(ArgumentRange(required, most))}:",
            Expected = written
        };
    }

    /// <summary>"no", "2", "at least 1" or "1 to 2", as how many arguments are taken is said.</summary>
    internal static string ArgumentRange(int required, int most) =>
        most == int.MaxValue ? $"at least {required}"
        : most == 0 ? "no"
        : required == most ? $"{required}"
        : $"{required} to {most}";

    /// <summary>A number or a range of them with its noun: "1 argument", "1 to 2 arguments".</summary>
    internal static string CountOfArguments(string count) =>
        count is "1" or "at least 1" ? $"{count} argument" : $"{count} arguments";

    private static string Arguments(int n) => CountOfArguments($"{n}");

    /// <summary>
    /// What running a call of the wrong number of arguments says, for a definition that is read and not run.
    /// </summary>
    /// <param name="subject">What takes them, such as "The function add".</param>
    /// <param name="written">How it is called, such as "(add a b)".</param>
    /// <param name="definedAt">Where running it would point for where it was defined, if it would.</param>
    /// <param name="at">Where the call is.</param>
    internal static Diagnostic ArityDiagnostic(string subject, string name, string written, int required, int most,
        SourcePosition definedAt, int given, SourcePosition at) =>
        Placed(WrongArity("", at,
            new Takes(subject, written, required, most == int.MaxValue, definedAt, name)
                { Optional = most == int.MaxValue ? 0 : most - required },
            given).Diagnostic, at);

    // Some are placed where they are thrown from, which these are not.
    private static Diagnostic Placed(Diagnostic diagnostic, SourcePosition call) =>
        diagnostic.Primary is { At.IsKnown: false } primary
            ? diagnostic with { Primary = primary with { At = call } }
            : diagnostic;

    // "(name a b)", or "(name a & more)".
    private static string Written(string head, IEnumerable<string> parameters) =>
        $"({string.Join(' ', parameters.Prepend(head))})";

    // What a function or a macro of a built-in module is called in a program, which has its own name for the module:
    // f/where. A definition there has no place to point at.
    private static string? NameIn(List? call, SourcePosition definedAt) =>
        !definedAt.IsKnown && call?.First is Symbol head && head.Name.IndexOf('/') > 0 ? head.Name : null;

    private static EvalException WrongArity(ClosureValue closure, int given, SourcePosition at, List? call)
    {
        var required = closure.Required;
        var optional = closure.OptionalCount;
        var more = closure.TakesMore;
        var name = NameIn(call, closure.DefinedAt) ?? closure.Name;
        var subject = name is null ? "function" : $"function {name}";
        var parameters = closure.Written().ToArray();
        var written = name is null
            ? $"(lambda ({string.Join(' ', parameters)}) ...)"
            : Written(name, parameters);
        var takes = more ? $"at least {required}" : optional > 0 ? $"{required} to {required + optional}" : $"{required}";
        return WrongArity(
            $"The {subject} takes {takes} argument(s) but was given {given}",
            at,
            new Takes(name is null ? "This function" : $"The {subject}", written, required,
                more, closure.DefinedAt, name ?? "the function") { Optional = more ? 0 : optional },
            given);
    }

    private static EvalException WrongArity(RecordType type, int given, SourcePosition definedAt) =>
        WrongArity($"{type.Name} takes {type.Fields.Length} argument(s) but was given {given}", default,
            new Takes($"The record {type.Name}", Written(type.Name, type.Fields), type.Fields.Length, false,
                definedAt, type.Name),
            given);

    internal static EvalException WrongArity(GenericFunction generic, int given, SourcePosition at)
    {
        var message = generic.ArityError ?? $"{generic.Name} takes {generic.Arity} argument(s) but was given {given}";
        if (generic.Parameters is not { } parameters) return new EvalException(message, at);
        return WrongArity(message, at,
            new Takes($"The function {generic.Name}",
                Written(generic.Name, parameters.Select(p => p.ToSyntax())), generic.Arity, false,
                generic.DefinedAt, generic.Name),
            given);
    }

    private static EvalException WrongArity(MacroValue macro, int given, SourcePosition at, List? call)
    {
        var name = NameIn(call, macro.DefinedAt) ?? macro.Name;
        var (required, variadic) = PatternArity(macro.Parameters);
        return WrongArity(
            $"The macro {name} takes {(variadic ? "at least " : "")}{required} argument(s) but was given {given}",
            at,
            new Takes($"The macro {name}",
                Written(name, macro.Parameters.Select(p => p.ToSyntax())), required, variadic,
                macro.DefinedAt, name),
            given);
    }
}
