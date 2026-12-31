namespace Lispish;

public sealed partial class Evaluator
{
    // (name String), or C#'s (string name), where a function's parameter goes. Null if neither word names a type.
    private static EvalException? TypedParameter(SExprBase parameter, Environment env)
    {
        if (parameter is not List { Count: 2 } pair
            || pair[0] is not Symbol { Package: null } first || pair[1] is not Symbol { Package: null } second)
            return null;

        bool IsTypeName(Symbol word) =>
            BuiltInType.All.ContainsKey(word.Name) || DotNet.TryFindType(ExpandTypeName(word, env), out _);

        var (name, written) = (first, second);
        if (!IsTypeName(written))
        {
            (name, written) = (second, first);
            if (!IsTypeName(written)) return null;
        }

        var annotated = $"({name.Name} :type {TypeSyntax.Canonical(written.Name)})";
        return new EvalException($"A type is written after :type, got {parameter.ToSyntax()}", parameter.Position)
        {
            Explain = _ => new Diagnostic("Type on a parameter")
            {
                Primary = new Label(default, "this has no :type"),
                Hint = $"Write it as {annotated}.",
                Fixes = parameter.Position.IsKnown
                        && FixEdits.Rewrite(parameter.Position, parameter,
                            new List([name, new KeywordValue("type"), new Symbol(TypeSyntax.Canonical(written.Name))]), "Add :type", Confidence.Certain) is { } fix
                    ? [fix] : []
            }
        };
    }
}
