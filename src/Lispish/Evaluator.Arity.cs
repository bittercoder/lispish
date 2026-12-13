namespace Lispish;

// A call with the wrong number of arguments is shown with what the function takes, and where that was written. The
// diagnostic is only made when the error is shown.
public sealed partial class Evaluator
{
    // What takes the arguments, as "The function add", and how, as "(add a b)".
    private sealed record Takes(
        string Subject, string Written, int Required, bool Variadic, SourcePosition DefinedAt, string Name);

    private static EvalException WrongArity(string message, SourcePosition at, Takes signature, int given) =>
        new(message, at) { Explain = _ => ExplainArity(signature, given) };

    private static Diagnostic ExplainArity(Takes signature, int given)
    {
        var (subject, written, required, variadic, definedAt, name) = signature;
        var count = required == 0 && !variadic ? "no arguments" : Arguments(required);
        return new Diagnostic("Wrong number of arguments")
        {
            Primary = new Label(default, $"{Arguments(given)} given"),
            Secondary = definedAt.IsKnown ? [new Label(definedAt, $"{name} is defined here")] : [],
            ExpectedIntro = $"{subject} takes {(variadic ? "at least " : "")}{count}:",
            Expected = written
        };

        static string Arguments(int n) => n == 1 ? "1 argument" : $"{n} arguments";
    }

    // "(name a b)", or "(name a & more)".
    private static string Written(string head, IEnumerable<string> parameters) =>
        $"({string.Join(' ', parameters.Prepend(head))})";

    private static EvalException WrongArity(ClosureValue closure, int given, SourcePosition at)
    {
        var required = closure.Parameters.Length - (closure.IsVariadic ? 1 : 0);
        var subject = closure.Name is null ? "function" : $"function {closure.Name}";
        var parameters = closure.IsVariadic
            ? [.. closure.Parameters[..^1], "&", closure.Parameters[^1]]
            : closure.Parameters.ToArray();
        var written = closure.Name is null
            ? $"(lambda ({string.Join(' ', parameters)}) ...)"
            : Written(closure.Name, parameters);
        return WrongArity(
            $"The {subject} takes {(closure.IsVariadic ? "at least " : "")}{required} argument(s) but was given {given}",
            at,
            new Takes(closure.Name is null ? "This function" : $"The {subject}", written, required,
                closure.IsVariadic, closure.DefinedAt, closure.Name ?? "the function"),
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

    private static EvalException WrongArity(MacroValue macro, int given, SourcePosition at)
    {
        var variadic = macro.Parameters.Count >= 2 && IsRestMarker(macro.Parameters[macro.Parameters.Count - 2]);
        var required = macro.Parameters.Count - (variadic ? 2 : 0);
        return WrongArity(
            $"The macro {macro.Name} takes {(variadic ? "at least " : "")}{required} argument(s) but was given {given}",
            at,
            new Takes($"The macro {macro.Name}",
                Written(macro.Name, macro.Parameters.Select(p => p.ToSyntax())), required, variadic,
                macro.DefinedAt, macro.Name),
            given);
    }
}
