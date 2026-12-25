using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (unquote x) outside a quasiquote, which is an error.
/// </summary>
internal sealed class UnquoteForm() : KernelForm("unquote")
{
    protected override Evaluator.SpecialForm Describe() => new("(unquote x)", "Marks x, inside a quasiquote, to be evaluated and put in its place. ,x is short for it. It is an error outside a quasiquote.")
    {
        Parts = [FormPart.Code("form")]
    };

    public override Step Evaluate(EvalContext context, List form) => throw Outside(form);

    private static EvalException Outside(List form) =>
        new("unquote (,) can only be used inside a quasiquote (`)", form.Position);
}

/// <summary>
/// (unquote-splicing x) outside a quasiquote, which is an error.
/// </summary>
internal sealed class UnquoteSplicingForm() : KernelForm("unquote-splicing")
{
    protected override Evaluator.SpecialForm Describe() => new("(unquote-splicing list)", "Marks a list, inside a quasiquote, to have its items put in its place. ,@x is short for it. It is an error outside a quasiquote.")
    {
        Parts = [FormPart.Code("list")],
        Arity = Evaluator.Arity.Unchecked
    };

    public override Step Evaluate(EvalContext context, List form) => throw Outside(form);

    // It is run where no template takes it: with none around it, or in the code of a , or ,@ within one.
    private static EvalException Outside(List form) =>
        new("unquote-splicing (,@) can only be used inside a quasiquote (`)", form.Position)
        {
            Details = new Diagnostic("Nothing to splice into")
            {
                Primary = new Label(default, "this is in code that is run, not in a ` template"),
                Text = "unquote-splicing (,@) can only be used inside a quasiquote (`).",
                Hint = "Write ` before the list that it splices into, as in `(1 ,@parts)."
            }
        };
}
