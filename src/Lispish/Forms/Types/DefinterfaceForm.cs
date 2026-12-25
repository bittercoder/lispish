using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (definterface Name member...).
/// </summary>
internal sealed class DefinterfaceForm() : KernelForm("definterface")
{
    protected override Evaluator.SpecialForm Describe() => new("(definterface Name member...)", "Makes a public .NET interface, which Name stands for in the current scope.")
    {
        Parts = [.. P.WithMembers("member", FormPart.Defines("name", DefinitionKind.Interface))]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Evaluator.Reading(form, env, evaluator.EvalDefinterface));
    }
}
