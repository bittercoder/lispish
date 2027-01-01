namespace Lispish;

/// <summary>
/// (language [:types mode]) says how the file that it is written in is judged by <c>lispish check</c> and an editor. It
/// does nothing as the program runs.
/// </summary>
internal sealed class LanguageForm() : BuiltInForm("language")
{
    protected override Evaluator.SpecialForm Describe() => new("(language [:types mode])",
        "Settings for this file, written before any other form. With :types :strict, results are declared or worked out, a value of unknown type is not given to a typed parameter without expect or matches?, and a match covers every case; check and the editor report what does not. :types :loose, the default, asks none of that. It overrides the project's (:language ...). Running does the same either way.")
    {
        CheckStatically = static (_, form) => Require(form),
        Example = "(language :types :strict)",
        Parts = [FormPart.Data("[:types mode]") with { IsBody = true }],
        Arity = Evaluator.Arity.Unchecked
    };

    private static void Require(List form)
    {
        if (LanguageClause.Wrong(form) is { } wrong) throw wrong;
    }

    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list);
        context.RequireLanguagePlace(list);
        return Step.Value(NilValue.Instance);
    }
}
