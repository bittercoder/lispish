namespace Lispish;

/// <summary>What fn, lambda and their async forms make of what is written in them.</summary>
internal static class Lambdas
{
    // (fn [param...] body...) creates a closure over the current environment.
    internal static SExprBase Make(Evaluator evaluator, List list, Environment env, bool running = true)
    {
        var form = ((Symbol)list.First).Name;
        var parameters = list.Count >= 2 ? BindingList.Of(list[1], form) : null;
        if (list.Count < 3 || parameters is null)
        {
            var notParameters = list.Count >= 2 && parameters is null;
            // lambda's parameters are written in a list.
            var written = form.StartsWith("fn", StringComparison.Ordinal) ? "vector" : "list";
            throw Evaluator.BadForm($"{form} expects ({form} [parameter...] body...)", list, env,
                notParameters ? list[1] : null, notParameters ? $"this is not a {written} of parameters" : null);
        }

        var closure = evaluator.MakeClosure(null, parameters, list.Rest.Rest, env, list.Position, running);
        return closure with { IsLambda = true, DefinedAt = list[1].Position };
    }
}
