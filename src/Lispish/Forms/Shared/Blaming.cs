namespace Lispish;

/// <summary>What raise-error and check-on-error share: blaming an argument of the function around them.</summary>
internal static class Blaming
{
    internal static EvalException BadOption(string message, SourcePosition at, string label, string hint) =>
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
    internal static Raised Blame(Raised raised, SExprBase written, Environment env)
    {
        if (written is Symbol { Package: null } name)
            for (var scope = env; scope is not null; scope = scope.Parent)
                if ((scope.Closure is { } closure && closure.Parameters.Contains(name.Name)
                        || scope.Expanding is { } expanding && Evaluator.NamesIn(expanding.Macro.Parameters).Contains(name.Name))
                    && scope.TryLookup(name.Name, out var value))
                    return raised with { Scope = scope, Parameter = name.Name, Value = value };

        throw BadOption(
            $"raise-error: :blame names a parameter of a function or macro around it, and {written.ToSyntax()} is not one",
            written.Position, "this is not such a parameter", "Name one of the parameters, as they are written there.");
    }
}
