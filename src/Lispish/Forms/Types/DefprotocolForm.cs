using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defprotocol name (function (parameter...))...).
/// </summary>
internal sealed class DefprotocolForm() : KernelForm("defprotocol")
{
    protected override Evaluator.SpecialForm Describe() => new("(defprotocol name (function (parameter...))...)", "Declares a generic function for each signature.")
    {
        Parts = [FormPart.Defines("name", DefinitionKind.Interface), FormPart.Data("[signature...]")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Evaluator.Reading(form, env, Evaluator.EvalDefprotocol));
    }
}
