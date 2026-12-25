using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defgeneric name (parameter...)).
/// </summary>
internal sealed class DefgenericForm() : KernelForm("defgeneric")
{
    protected override Evaluator.SpecialForm Describe() => new("(defgeneric name (parameter...))", "Binds a generic function with no methods in the current scope.")
    {
        Parts = [FormPart.Defines("name", DefinitionKind.Generic), FormPart.Data("list of parameters"), FormPart.Data("[doc]") with { IsBody = true }]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Evaluator.Reading(form, env, Evaluator.EvalDefgeneric));
    }
}
