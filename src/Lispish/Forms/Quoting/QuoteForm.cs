namespace Lispish;

/// <summary>
/// (quote x) gives x as it is written.
/// </summary>
internal sealed class QuoteForm() : KernelForm("quote")
{
    protected override Evaluator.SpecialForm Describe() => new("(quote x)", "Gives x as it is written, without evaluating it. 'x is short for it.")
    {
        Check = FormErrors.OneArgument("quote"),
        Parts = [FormPart.Data("form") with { Special = PartSpecial.Quoted }]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        return Step.Value(form[1]);
    }
}
