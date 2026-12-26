using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (let [name value...] body...) binds the names one after another, then evaluates the body, the last of it in place of
/// the form. While it waits for a value, the state is the bindings from that name on and the scope is the name's; while it
/// waits in the body, there is no scope and the state is what is left of the body.
/// </summary>
internal sealed class LetForm() : WaitingForm("let")
{
    protected override Evaluator.SpecialForm Describe() => new("(let [name value...] body...)", "Evaluates the body with each name bound to its value, in order.")
    {
        CheckStatically = static (context, form) => Check(form, context.WrittenIn),
        Example = "(let [x 1 y 2] (+ x y))",
        WrittenParts = ["name", "value", "body"],
        Fits = static f => f.Length >= 3 && Evaluator.IsBindings(f[1]),
        Parts = [P.Bindings(FormPart.Code("value")), FormPart.Code("body...")],
        Layout = FormLayout.Block
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        var bindings = Bindings(form, env);
        var scope = env;
        for (var rest = bindings; !rest.IsEmpty; rest = rest.Rest.Rest)
        {
            var name = NameAt(rest, env, form);
            // Each name has a scope of its own, so that a function made earlier doesn't see a later binding. The
            // value is evaluated inside it, so that a function can call itself.
            scope = new Environment(scope);
            scope.Bind(name.Name, evaluator.Named(evaluator.Eval(rest.Rest.First, scope), name.Name));
        }

        if (bindings.IsEmpty) scope = new Environment(env); // the body's definitions stay inside the let
        return new Step(evaluator.EvalAllButLast(form.Rest.Rest, scope), scope);
    }

    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        var bindings = Bindings(form, env);
        if (!bindings.IsEmpty) return ForValue(bindings, env, ref progress);

        env = new Environment(env);
        return Bodies.Start(form.Rest.Rest, env, ref progress);
    }

    // It is binding while there is a scope for the name that is waited for, and in the body once there is none.
    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress) =>
        progress.Scope is { } scope
            ? Bound(evaluator, form, value, scope, ref env, ref progress)
            : Bodies.Next(env, ref progress);

    // The first phase: the value of the name at the front of the bindings is waited for, in that name's scope.
    private static Wait ForValue(List bindings, Environment outer, ref Progress progress)
    {
        NameAt(bindings, outer);
        (progress.State, progress.Scope) = (bindings, new Environment(outer));
        return Wait.For(bindings.Rest.First, progress.Scope);
    }

    // The name is bound, and then there is the next name's value, or else the second phase, which is the body.
    private static Wait Bound(Evaluator evaluator, List form, SExprBase value, Environment scope,
        ref Environment env, ref Progress progress)
    {
        var bindings = (List)progress.State!;
        var name = ((Symbol)bindings.First).Name;
        scope.Bind(name, evaluator.Named(value, name));
        if (!bindings.Rest.Rest.IsEmpty) return ForValue(bindings.Rest.Rest, scope, ref progress);

        (env, progress.Scope) = (scope, null);
        return Bodies.Start(form.Rest.Rest, env, ref progress);
    }

    private static List Bindings(List form, Environment env) => form.Count >= 2 && BindingList.Of(form[1], "let") is { } bindings
        ? bindings
        : throw Evaluator.BadForm("let expects (let [name value...] body...)", form, env,
            form.Count >= 2 ? form[1] : null, form.Count >= 2 ? "this is not a vector of names and values" : null);

    // The name at the front of what is left of the bindings, which has a value after it.
    private static Symbol NameAt(List rest, Environment env, List? form = null)
    {
        if (rest.First is not Symbol { Package: null } name)
        {
            var message = $"let: expected a name to bind, got {rest.First.ToSyntax()}";
            throw new EvalException(message, rest.First.Position)
            {
                Explain = form is null ? null : Explainer(form, message)
            };
        }

        if (rest.Rest.IsEmpty) throw new EvalException($"let: {name.Name} has no value", name.Position);

        Evaluator.RequireBindable(name, env);
        return name;
    }

    // Apart from NameAt, which would otherwise allocate the closure's captures for every binding.
    private static Func<SourcePosition, Diagnostic> Explainer(List form, string message) =>
        _ => ExplainPairs(form) ?? new Diagnostic(message);

    // (let ((x 1) (y 2)) ...), with each name and its value in a list, as Scheme and Common Lisp write them.
    private static Diagnostic? ExplainPairs(List form)
    {
        if (BindingList.Of(form.Rest.First) is not { } bindings
            || !bindings.All(item => item is List { Count: 2 } pair && pair.First is Symbol { Package: null }))
            return null;

        var flat = VectorValue.Of(bindings.SelectMany(pair => (List)pair));
        var corrected = new List([.. form.Select((item, i) => i == 1 ? flat : item)]);
        return Evaluator.Corrected(
            new Diagnostic("let takes names and values in one vector")
            {
                Primary = new Label(default, "this name and value are in a list of their own")
            },
            form.Position, form, corrected, Confidence.Certain, "Take the parentheses from around each name and value",
            "Write the names and values one after another. Did you mean:");
    }

    // What running it would refuse of how it is written, for an editor to report without running it.
    private static void Check(List form, Environment env)
    {
        for (var rest = Bindings(form, env); !rest.IsEmpty; rest = rest.Rest.Rest) NameAt(rest, env, form);
    }
}
