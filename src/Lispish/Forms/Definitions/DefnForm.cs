using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defn name [doc] [parameter...] body...) and defn-async bind a name to a function. There is nothing to wait for, as the
/// body is run later.
/// </summary>
internal sealed class DefnForm(bool isAsync) : KernelForm(isAsync ? "defn-async" : "defn")
{
    protected override Evaluator.SpecialForm Describe() => new(
        $"({Name} name [doc] [parameter...] [:returns type] body...)",
        isAsync
            ? "Defines a function that can await, and gives a task when called."
            : "Defines a function. A string before the parameters, or before more body forms, is its doc.")
    {
        CheckStatically = (context, form) => Make(Reach(context).Item1, form, context.WrittenIn, running: false),
        Example = isAsync ? "(defn-async wait [ms] (delay-async ms))" : "(defn add [a b] (+ a b))",
        WrittenParts = ["name", "parameter", "parameters", "body"],
        Fits = static f => f.Length >= 4 && f[1] is Symbol && Evaluator.IsSymbolList(f[2]),
        Parts =
        [
            FormPart.Defines("name", DefinitionKind.Function), P.Docstring,
            P.Parameters("vector of parameters"), P.Option(":returns"), P.Deferred("body...")
        ],
        Arity = new(3, int.MaxValue, "name", "vector of parameters", "body")
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        var (name, closure) = Make(evaluator, form, env);
        env.DefineChecked(name.Name, isAsync ? evaluator.AsyncFunction(closure) : closure);
        return Step.Value(name);
    }

    private (Symbol Name, ClosureValue Function) Make(Evaluator evaluator, List form, Environment env, bool running = true)
    {
        EvalException Wrong(SExprBase? wrong = null, string? label = null) =>
            Evaluator.BadForm($"{Name} expects ({Name} name [parameter...] body...)", form, env, wrong, label);

        if (form.Count < 3) throw Wrong();
        if (form[1] is not Symbol { Package: null } name) throw Wrong(form[1], "this is not a name");

        var at = DefnLayout.ParametersAt(form);
        var written = form[at];
        if (BindingList.Of(written, Name) is not { } parameters) throw Wrong(written, "this is not a vector of parameters");
        var body = form.Rest.Rest.Rest;
        if (at == 3) body = body.Rest;
        if (body.IsEmpty) throw NoBody(name.Name, written, form.Position);

        Evaluator.RequireBindable(name, env);
        var closure = evaluator.MakeClosure(name.Name, parameters, body, env, form.Position, running);
        var doc = at == 3 ? OptionNotes.AddTo(((StringValue)form[2]).Value, Evaluator.SplitTypes(parameters)) : closure.Doc;
        return (name, closure with { DefinedAt = written.Position, Doc = doc });
    }

    private EvalException NoBody(string name, SExprBase parameters, SourcePosition formAt) =>
        new($"{Name}: {name} has no body", parameters.Position.IsKnown ? parameters.Position : formAt)
    {
        Explain = _ => new Diagnostic("Missing body")
        {
            Primary = new Label(default, "this function has no body"),
            Hint = $"Write what it does after the parameters, as in ({Name} {name} {parameters.ToSyntax()} "
                + (isAsync ? "(delay-async 100))." : "nil).")
        }
    };
}
