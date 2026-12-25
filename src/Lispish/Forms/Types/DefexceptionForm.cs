using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defexception Name [:base Type] (field...)).
/// </summary>
internal sealed class DefexceptionForm() : KernelForm("defexception")
{
    protected override Evaluator.SpecialForm Describe() => new("(defexception Name [:base Type] (field...))", "Makes a .NET exception class, which Name stands for. A field is a name, or (name Type).", "Type")
    {
        Parts = [FormPart.Defines("name", DefinitionKind.Class), FormPart.Data("[rest...]")],
        Arity = new(2, 4, "name", "list of fields")
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Evaluator.Reading(form, env, evaluator.EvalDefexception));
    }
}
