using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (extend type protocol (function (parameter...) body...)...).
/// </summary>
internal sealed class ExtendForm() : KernelForm("extend")
{
    protected override Evaluator.SpecialForm Describe() => new("(extend type protocol (function (parameter...) body...)...)", "Adds methods of a protocol's functions, specialised on the first parameter, for a type.", "type")
    {
        Parts = [FormPart.Data("type"), P.Value("protocol"), P.Group("[method...]", FormPart.Data("name"), P.Parameters("list of parameters"), P.Deferred("[body...]"))]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Evaluator.Reading(form, env, evaluator.EvalExtend));
    }
}
