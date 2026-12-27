namespace Lispish;

public sealed partial class Evaluator
{
    // (name string), or C#'s (string name), where a function's parameter goes. Null if neither word names a type.
    private static EvalException? TypedParameter(SExprBase parameter, Environment env)
    {
        if (parameter is not List { Count: 2 } pair
            || pair[0] is not Symbol { Package: null } first || pair[1] is not Symbol { Package: null } second)
            return null;

        System.Type? type;
        var (name, written) = (first, second);
        if (!DotNet.TryFindType(ExpandTypeName(written, env), out type))
        {
            (name, written) = (second, first);
            if (!DotNet.TryFindType(ExpandTypeName(written, env), out type)) return null;
        }

        return new EvalException($"Parameters have no types, got {parameter.ToSyntax()}", parameter.Position)
        {
            Explain = _ => new Diagnostic("Type on a parameter")
            {
                Primary = new Label(default, $"write {name.Name} without a type"),
                Text = "A function's parameters are names only.",
                ExpectedIntro = "To require a type, start the body with:",
                Expected = TypeCheck(name.Name, type, written.Name),
                Hint = "And write the parameter as its name alone:",
                Fixes = FixEdits.Rewrite(parameter.Position, parameter, name, "Remove the type", Confidence.Suggestion)
                    is { } fix ? [fix] : []
            }
        };
    }

    private static string TypeCheck(string name, System.Type type, string written)
    {
        var (test, expected) = System.Type.GetTypeCode(type) switch
        {
            System.TypeCode.String => ($"(string? {name})", "a string"),
            >= System.TypeCode.SByte and <= System.TypeCode.UInt64 => ($"(integer? {name})", "a whole number"),
            >= System.TypeCode.Single and <= System.TypeCode.Decimal => ($"(number? {name})", "a number"),
            _ => ($"(instance? (typeof {written}) {name})",
                ("AEIOU".Contains(char.ToUpperInvariant(written[0])) ? "an " : "a ") + written)
        };
        return $"(check-arg {name} {test} \"{expected}\")";
    }
}
