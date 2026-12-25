namespace Lispish;

/// <summary>A form that defines something in the scope it is written in, and gives what it made or its name.</summary>
internal abstract class DefinitionForm(string name) : KernelForm(name)
{
    public sealed override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Define(evaluator, form, env));
    }

    protected abstract SExprBase Define(Evaluator evaluator, List form, Environment env);
}
