using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (quote x) gives x as it is written.
/// </summary>
internal sealed class QuoteForm() : KernelForm("quote")
{
    protected override Evaluator.SpecialForm Describe() => new("(quote x)", "Gives x as it is written, without evaluating it. 'x is short for it.")
    {
        Parts = [FormPart.Data("form") with { Special = PartSpecial.Quoted }]
    };

    public override Step Evaluate(EvalContext context, List form) => Step.Value(form.Count == 2
        ? form[1]
        : throw Evaluator.Misshapen("quote takes exactly one argument", form));
}
