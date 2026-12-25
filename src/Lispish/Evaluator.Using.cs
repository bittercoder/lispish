using P = Lispish.CoreFormParts;

namespace Lispish;

public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> UsingForms => new()
    {
        ["using"] = new("(using (name value...) body...)", "Like let for things that must be disposed of, which happens to each, last first, however the body is left.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalUsing(form, context.KernelScope)), CheckStatically = static (form, scope) => CheckUsing(form, scope), Example = "(using (reader (new System.IO.StringReader \"a\")) (.ReadLine reader))", WrittenParts = ["name", "value", "body"], Fits = static f => f.Length >= 3 && IsBindings(f[1]), Parts = [P.Bindings(P.Value("value")), FormPart.Code("body...")], Waiting = Waiting.Using, MayWait = true }
    };

    // (using (name value...) body...) is let for things that must be disposed of, which happens to each, last first,
    // however the body is left. In an async function a using is always evaluated by UsingAsync, whether or not it
    // awaits anything itself.
    private SExprBase EvalUsing(List form, Environment env) => Using(UsingBindings(form, env), form.Rest.Rest, env);

    private static List UsingBindings(List form, Environment env) => form.Count >= 2 && form[1] is List bindings
        ? bindings
        : throw BadForm("using expects (using (name value...) body...)", form, env,
            form.Count >= 2 ? form[1] : null, form.Count >= 2 ? "this is not a list of names and values" : null);

    private SExprBase Using(List bindings, List body, Environment env)
    {
        if (bindings.IsEmpty) return EvalBody(body, new Environment(env));

        var name = ResourceName(bindings);
        var scope = new Environment(env);
        var value = Eval(bindings.Rest.First, scope);
        var resource = value switch
        {
            DotNetObject { Value: IDisposable disposable } => disposable,
            NilValue => null,
            DotNetObject { Value: IAsyncDisposable } => throw new EvalException(
                $"using: {name.Name} can only be disposed of in define-async or async-lambda", name.Position),
            _ => throw CannotDispose(value, name)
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

    // Using, in an async function, where what can be disposed of asynchronously is.
    private async ValueTask<SExprBase> UsingAsync(List bindings, List body, Environment env)
    {
        if (bindings.IsEmpty) return await Carry(EvalBodyAsync(body, new Environment(env)));

        var name = ResourceName(bindings);
        var scope = new Environment(env);
        var value = await Carry(EvalAsync(bindings.Rest.First, scope, tail: false));
        var resource = value switch
        {
            DotNetObject { Value: IAsyncDisposable or IDisposable } disposable => disposable.Value,
            NilValue => null,
            _ => throw CannotDispose(value, name)
        };
        scope.Define(name.Name, value);
        try
        {
            return await Carry(UsingAsync(bindings.Rest.Rest, body, scope));
        }
        finally
        {
            if (resource is IAsyncDisposable asynchronous) await Carry(DisposeAsync(asynchronous, name));
            else Dispose((IDisposable?)resource, name);
        }
    }

    // What running a using would refuse of how it is written, for an editor to report without running it.
    private static void CheckUsing(List form, Environment env)
    {
        for (var rest = UsingBindings(form, env); !rest.IsEmpty; rest = rest.Rest.Rest) ResourceName(rest);
    }

    private static Symbol ResourceName(List bindings)
    {
        if (bindings.First is not Symbol { Package: null } name)
            throw new EvalException(
                $"using: expected a name to bind, got {bindings.First.ToSyntax()}", bindings.First.Position);
        RequireBindable(name);
        if (bindings.Rest.IsEmpty) throw new EvalException($"using: {name.Name} has no value", name.Position);
        return name;
    }

    private static EvalException CannotDispose(SExprBase value, Symbol name) =>
        new($"using: {value.ToSyntax()} cannot be disposed", name.Position);

    private async ValueTask DisposeAsync(IAsyncDisposable resource, Symbol name)
    {
        try
        {
            await Resuming(resource.DisposeAsync().AsTask());
        }
        catch (Exception e) when (e is not EvalException)
        {
            throw DisposeFailed(e, name);
        }
    }

    private static EvalException DisposeFailed(Exception e, Symbol name) =>
        new($"using: disposing {name.Name} failed: {e.Message}", name.Position, e);

    private static void Dispose(IDisposable? resource, Symbol name)
    {
        try
        {
            resource?.Dispose();
        }
        catch (Exception e) when (e is not EvalException)
        {
            throw DisposeFailed(e, name);
        }
    }
}
