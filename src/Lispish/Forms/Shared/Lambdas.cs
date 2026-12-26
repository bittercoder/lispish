namespace Lispish;

/// <summary>What fn, lambda and their async forms make of what is written in them.</summary>
internal static class Lambdas
{
    // (fn [param...] body...) creates a closure over the current environment.
    internal static SExprBase Make(List list, Environment env)
    {
        if (list.Count < 3 || BindingList.Of(list[1]) is not { } parameters)
        {
            var form = ((Symbol)list.First).Name;
            var notParameters = list.Count >= 2 && BindingList.Of(list[1]) is null;
            throw Evaluator.BadForm($"{form} expects ({form} [parameter...] body...)", list, env,
                notParameters ? list[1] : null, notParameters ? "this is not a list of parameters" : null);
        }

        var closure = Evaluator.MakeClosure(null, parameters, list.Rest.Rest, env, list.Position);
        return closure with { IsLambda = true, DefinedAt = parameters.Position };
    }
}
