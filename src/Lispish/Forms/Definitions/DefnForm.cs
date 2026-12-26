using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defn name [doc] [parameter...] body...) and defn-async bind a name to a function. There is nothing to wait for, as the
/// body is run later.
/// </summary>
internal sealed class DefnForm(bool isAsync) : KernelForm(isAsync ? "defn-async" : "defn")
{
    protected override Evaluator.SpecialForm Describe() => new(
        $"({Name} name [doc] [parameter...] body...)",
        isAsync
            ? "Defines a function that can await, and gives a task when called."
            : "Defines a function. A string before the parameters, or before more body forms, is its doc.")
    {
        CheckStatically = (context, form) => Make(form, context.WrittenIn),
        Example = isAsync ? "(defn-async wait [ms] (delay-async ms))" : "(defn add [a b] (+ a b))",
        WrittenParts = ["name", "parameter", "parameters", "body"],
        Fits = static f => f.Length >= 4 && f[1] is Symbol && Evaluator.IsSymbolList(f[2]),
        Parts =
        [
            FormPart.Defines("name", DefinitionKind.Function), P.Docstring,
            P.Parameters("list of parameters"), P.Deferred("body...")
        ],
        Arity = new(3, int.MaxValue, "name", "list of parameters", "body")
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        var (name, closure) = Make(form, env);
        env.DefineChecked(name.Name, isAsync ? evaluator.AsyncFunction(closure) : closure);
        return Step.Value(name);
    }

    private (Symbol Name, ClosureValue Function) Make(List form, Environment env)
    {
        var usage = $"{Name} expects ({Name} name [parameter...] body...)";
        if (form.Count < 3) throw Evaluator.BadForm(usage, form, env);
        if (form[1] is not Symbol { Package: null } name)
            throw Evaluator.BadForm(usage, form, env, form[1], "this is not a name");

        var rest = form.Rest.Rest;
        var doc = rest.Count > 1 && rest.First is StringValue text ? text.Value : null;
        if (doc is not null) rest = rest.Rest;
        if (BindingList.Of(rest.First) is not { } parameters)
            throw Evaluator.BadForm(usage, form, env, rest.First, "this is not a list of parameters");
        if (rest.Rest.IsEmpty) throw Evaluator.BadForm(usage, form, env, label: "this function has no body");

        Evaluator.RequireBindable(name, env);
        var closure = Evaluator.MakeClosure(name.Name, parameters, rest.Rest, env, form.Position);
        return (name, closure with { DefinedAt = rest.First.Position, Doc = doc ?? closure.Doc });
    }
}
