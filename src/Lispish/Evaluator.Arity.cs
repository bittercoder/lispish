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
            Explain = where => NamedInPairs(signature.Written, where) is { } corrected
                ? ExplainArity(signature, given) with
                {
                    Hint = "Arguments are given by position, without the names of the parameters. "
                        + $"Did you mean:\n\n    {corrected}"
                }
                : ExplainArity(signature, given)
        };

    private static Diagnostic ExplainArity(Takes signature, int given)
    {
        var (subject, written, required, variadic, definedAt, name) = signature;
        var count = required == 0 && !variadic && signature.Optional == 0 ? "no arguments"
            : signature.Optional > 0 && !variadic ? $"{required} to {Arguments(required + signature.Optional)}"
            : Arguments(required);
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
        var variadic = macro.Parameters.Count >= 2 && IsRestMarker(macro.Parameters[macro.Parameters.Count - 2]);
        var required = macro.Parameters.Count - (variadic ? 2 : 0);
        return WrongArity(
            $"The macro {name} takes {(variadic ? "at least " : "")}{required} argument(s) but was given {given}",
            at,
            new Takes($"The macro {name}",
                Written(name, macro.Parameters.Select(p => p.ToSyntax())), required, variadic,
                macro.DefinedAt, name),
            given);
    }
}
