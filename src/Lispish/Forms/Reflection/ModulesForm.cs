using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (modules) lists, in order, the names of the modules that have been loaded.
/// </summary>
internal sealed class ModulesForm() : KernelForm("modules")
{
    protected override Evaluator.SpecialForm Describe() => new("(modules)", "Lists, in order, the names of the modules that have been loaded.")
    {
        Parts = []
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        if (form.Count != 1) throw new EvalException("modules expects (modules)", form.Position);
        return Step.Value(new List([.. evaluator.LoadedModuleNames().Select(n => (SExprBase)new StringValue(n))]));
    }
}
