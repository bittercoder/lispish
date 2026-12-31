namespace Lispish;

/// <summary>
/// (declare rule...) says what goes with what among the arguments of the function whose body it starts. The function
/// takes it off its body, so it is only evaluated where it does not belong.
/// </summary>
internal sealed class DeclareForm() : KernelForm("declare")
{
    protected override Evaluator.SpecialForm Describe() => new("(declare rule...)",
        "First in a function's body, after its doc: rules between its arguments, checked when it is called and before running. "
        + "The rules are only, require, limit, exactly-one, at-most-one and together. "
        + "The word pure, on its own, says that the function only works out a result, which is checked.")
    {
        Example = "(declare (exactly-one path url))",
        Parts = [FormPart.Data("rule...")],
        Arity = Evaluator.Arity.Unchecked
    };

    public override Step Evaluate(EvalContext context, List form) =>
        throw new EvalException("declare: it goes first in the body of a defn or fn", form.Position)
        {
            Explain = _ => new Diagnostic("Declaration out of place")
            {
                Primary = new Label(default, "rules cannot be declared here"),
                Hint = "Write it after the parameters and doc string of a defn or fn. A method body takes none."
            }
        };
}
