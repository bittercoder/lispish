using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (names [:kind...] [option...]) lists what can be named where it is called.
/// </summary>
internal sealed class NamesForm() : KernelForm("names")
{
    protected override Evaluator.SpecialForm Describe() => new("(names [:kind...] [option...])", "Lists what can be named where it is called, each as a name and its kind. With no kinds, lists every one.")
    {
        CheckNames = static form => Evaluator.CheckOptionNames(Evaluator.SplitMetaOption(form.Rest).Options, "names", Evaluator.Kinds),
        Parts = [P.Value("[option...]")],
        Arity = Evaluator.Arity.Unchecked
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(evaluator.EvalNames(form, env));
    }
}
