namespace Lispish;

public sealed partial class Evaluator
{
    // (using (name value...) body...) is let for things that must be disposed of, which happens to each, last first,
    // however the body is left.
    private SExprBase EvalUsing(List form, Environment env)
    {
        if (form.Count < 2 || form[1] is not List bindings)
            throw new EvalException("using expects (using (name value...) body...)", form.Position);

        return Using(bindings, form.Rest.Rest, env);
    }

    private SExprBase Using(List bindings, List body, Environment env)
    {
        if (bindings.IsEmpty) return EvalBody(body, new Environment(env));

        if (bindings.First is not Symbol { Package: null } name)
            throw new EvalException(
                $"using: expected a name to bind, got {bindings.First.ToSyntax()}", bindings.First.Position);
        RequireBindable(name);
        if (bindings.Rest.IsEmpty) throw new EvalException($"using: {name.Name} has no value", name.Position);

        var scope = new Environment(env);
        var value = Eval(bindings.Rest.First, scope);
        var resource = value switch
        {
            DotNetObject { Value: IDisposable disposable } => disposable,
            NilValue => null,
            _ => throw new EvalException($"using: {value.ToSyntax()} cannot be disposed", name.Position)
        };
        scope.Define(name.Name, value);
        try
        {
            return Using(bindings.Rest.Rest, body, scope);
        }
        finally
        {
            Dispose(resource, name);
        }
    }

    private static void Dispose(IDisposable? resource, Symbol name)
    {
        try
        {
            resource?.Dispose();
        }
        catch (Exception e) when (e is not EvalException)
        {
            throw new EvalException($"using: disposing {name.Name} failed: {e.Message}", name.Position, e);
        }
    }
}
