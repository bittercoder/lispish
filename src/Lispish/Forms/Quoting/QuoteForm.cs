namespace Lispish;

/// <summary>
/// (quote x) gives x as it is written.
/// </summary>
internal sealed class QuoteForm() : KernelForm("quote")
{
    protected override Evaluator.SpecialForm Describe() => new("(quote x)", "Gives x as it is written, without evaluating it. 'x is short for it.")
    {
        CheckStatically = static (_, form) => Check(form),
        Parts = [FormPart.Data("form") with { Special = PartSpecial.Quoted }]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        Check(form);
        return Step.Value(form[1]);
    }

    private static void Check(List form)
    {
        if (form.Count != 2) throw Evaluator.Misshapen("quote takes exactly one argument", form);
    }
}
