using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defunion-types Name Type...).
/// </summary>
internal sealed class DefunionTypesForm() : KernelForm("defunion-types")
{
    protected override Evaluator.SpecialForm Describe() => new("(defunion-types Name Type...)", "Makes a union of .NET types, which needs .NET 11 or later.", "Type")
    {
        Parts = [FormPart.Data("[name]"), P.AnyClause(":members", P.Method), FormPart.Data("[type...]")],
        Arity = Evaluator.Arity.Unchecked
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(evaluator.EvalDefunionTypes(form, env));
    }
}
