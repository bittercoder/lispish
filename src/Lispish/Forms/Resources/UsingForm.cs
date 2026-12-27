using System.Runtime.ExceptionServices;
using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (using [name value...] body...) is let for things that must be disposed of, which happens to each, last first, however
/// the body is left. In an async function it is always run by waiting, whether or not it awaits anything itself.
/// </summary>
internal sealed class UsingForm() : WaitingForm("using")
{
    protected override Evaluator.SpecialForm Describe() => new("(using [name value...] body...)", "Like let for things that must be disposed of, which happens to each, last first, however the body is left.")
    {
        CheckStatically = static (context, form) => Check(form, context.WrittenIn),
        Example = "(using [reader (new System.IO.StringReader \"a\")] (.ReadLine reader))",
        WrittenParts = ["name", "value", "body"],
        Fits = static f => f.Length >= 3 && Evaluator.IsBindings(f[1]),
        Parts = [P.Bindings(P.Value("value")), FormPart.Code("body...")],
        MayWait = true
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Run(evaluator, Bindings(form, env), form.Rest.Rest, env));
    }

    // What can be disposed of asynchronously is, in an async function.
    private sealed record Resource(object? Value, Symbol Name, Resource? Outer);

    private enum Phase { Binding, Body, Disposing }

    private sealed class Using
    {
        public Phase Phase;
        public List Left = List.Empty; // the bindings, or the body, from what is waited for
        public Environment Scope = null!; // where it is waited for
        public Resource? Resources; // those still to be disposed of, the last made first
        public Symbol? Disposing;
        public SExprBase Result = NilValue.Instance;
        public ExceptionDispatchInfo? Failed; // to be thrown once all have been disposed of
    }

    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        var used = new Using();
        progress.State = used;
        return Bind(used, Bindings(form, env), form, env);
    }

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        var used = (Using)progress.State!;
        try
        {
            switch (used.Phase)
            {
                case Phase.Binding:
                    var name = (Symbol)used.Left.First;
                    var resource = value switch
                    {
                        DotNetObject { Value: IAsyncDisposable or IDisposable } disposable => disposable.Value,
                        NilValue => null,
                        _ => throw CannotDispose(value, name)
                    };
                    used.Scope.Define(name.Name, value);
                    used.Resources = new Resource(resource, name, used.Resources);
                    return Bind(used, used.Left.Rest.Rest, form, used.Scope);
                case Phase.Body:
                    used.Left = used.Left.Rest;
                    if (!used.Left.IsEmpty) return Wait.For(used.Left.First, used.Scope);
                    used.Result = value;
                    return Unwind(used);
                default:
                    return Unwind(used);
            }
        }
        catch (Exception error)
        {
            return Fail(used, error);
        }
    }

    public override bool Handles(in Progress progress) => true;

    public override Wait Caught(
        Evaluator evaluator, List form, Exception error, ref Environment env, ref Progress progress)
    {
        var used = (Using)progress.State!;
        if (used.Phase == Phase.Disposing && error is not EvalException) error = DisposeFailed(error, used.Disposing!);
        return Fail(used, error);
    }

    // Binds the first of what is left of the bindings, or runs the body if there are none.
    private static Wait Bind(Using used, List bindings, List form, Environment outer)
    {
        if (!bindings.IsEmpty) ResourceName(bindings, outer);
        used.Scope = new Environment(outer);
        if (!bindings.IsEmpty)
        {
            (used.Phase, used.Left) = (Phase.Binding, bindings);
            return Wait.For(bindings.Rest.First, used.Scope);
        }

        (used.Phase, used.Left) = (Phase.Body, form.Rest.Rest);
        return used.Left.IsEmpty ? Unwind(used) : Wait.For(used.Left.First, used.Scope);
    }

    private static Wait Fail(Using used, Exception error)
    {
        used.Failed = ExceptionDispatchInfo.Capture(error);
        return Unwind(used);
    }

    // Disposes of what has been bound. What goes wrong in that takes the place of whatever was on its way out.
    private static Wait Unwind(Using used)
    {
        used.Phase = Phase.Disposing;
        while (used.Resources is { } resource)
        {
            used.Resources = resource.Outer;
            try
            {
                if (resource.Value is IAsyncDisposable asynchronous)
                {
                    used.Disposing = resource.Name;
                    return Wait.Until(asynchronous.DisposeAsync().AsTask());
                }

                Dispose((IDisposable?)resource.Value, resource.Name);
            }
            catch (Exception error)
            {
                used.Failed = ExceptionDispatchInfo.Capture(
                    error is EvalException ? error : DisposeFailed(error, resource.Name));
            }
        }

        used.Failed?.Throw();
        return Wait.Value(used.Result);
    }

    private static List Bindings(List form, Environment env) => form.Count >= 2 && BindingList.Of(form[1], "using") is { } bindings
        ? bindings
        : throw Evaluator.BadForm("using expects (using [name value...] body...)", form, env,
            form.Count >= 2 ? form[1] : null, form.Count >= 2 ? "this is not a vector of names and values" : null);

    private static SExprBase Run(Evaluator evaluator, List bindings, List body, Environment env)
    {
        if (bindings.IsEmpty) return evaluator.EvalBody(body, new Environment(env));

        var name = ResourceName(bindings, env);
        var scope = new Environment(env);
        var value = evaluator.Eval(bindings.Rest.First, scope);
        var resource = value switch
        {
            DotNetObject { Value: IDisposable disposable } => disposable,
            NilValue => null,
            DotNetObject { Value: IAsyncDisposable } => throw new EvalException(
                $"using: {name.Name} can only be disposed of in defn-async or fn-async", name.Position)
            {
                Explain = _ => new Diagnostic("Cannot dispose of this here")
                {
                    Primary = new Label(default, $"disposing of {name.Name} has to be awaited"),
                    Hint = "Write the using in a function that can wait, as in (defn-async read [] (using ...))."
                }
            },
            _ => throw CannotDispose(value, name)
        };
        scope.Define(name.Name, value);
        try
        {
            return Run(evaluator, bindings.Rest.Rest, body, scope);
        }
        finally
        {
            Dispose(resource, name);
        }
    }

    // What running a using would refuse of how it is written, for an editor to report without running it.
    private static void Check(List form, Environment env)
    {
        for (var rest = Bindings(form, env); !rest.IsEmpty; rest = rest.Rest.Rest) ResourceName(rest, env);
    }

    private static Symbol ResourceName(List bindings, Environment env)
    {
        if (bindings.First is not Symbol { Package: null } name)
            throw new EvalException(
                $"using: expected a name to bind, got {bindings.First.ToSyntax()}", bindings.First.Position);
        Evaluator.RequireBindable(name, env);
        if (bindings.Rest.IsEmpty) throw new EvalException($"using: {name.Name} has no value", name.Position);
        return name;
    }

    private static EvalException CannotDispose(SExprBase value, Symbol name) =>
        new($"using: {value.ToSyntax()} cannot be disposed", name.Position);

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
