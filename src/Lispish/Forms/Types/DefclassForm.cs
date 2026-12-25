using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defclass Name option... member...).
/// </summary>
internal sealed class DefclassForm() : KernelForm("defclass")
{
    protected override Evaluator.SpecialForm Describe() => new("(defclass Name option... member...)", "Makes a public .NET class, which Name stands for in the current scope. Methods run their bodies as functions.")
    {
        Redefinable = Redefinition.ByModuleMacro,
        Parts = [.. P.WithMembers("more", FormPart.Defines("name", DefinitionKind.Class))]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Evaluator.Reading(form, env, evaluator.EvalDefclass));
    }
}
