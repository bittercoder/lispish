using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (needs name...), which only the files of the core library are read for.
/// </summary>
internal sealed class NeedsForm() : KernelForm("needs")
{
    protected override Evaluator.SpecialForm Describe() => new("(needs name...)", "The first form of a file of the core library: the files it uses, which are loaded before it.")
    {
        Parts = [FormPart.Data("[name...]")],
        Arity = Evaluator.Arity.Unchecked
    };

    public override Step Evaluate(EvalContext context, List form) => throw NotFirst(form);

    private static EvalException NotFirst(List form) =>
        new("needs must be the first form of a file of the core library", form.Position)
        {
            Details = new Diagnostic("Only for the core library")
            {
                Primary = new Label(default, "only the core library's own files are loaded by what they need"),
                Text = "needs must be the first form of a file of the core library.",
                Hint = "To use another file, write (require \"file.lsp\") instead."
            }
        };
}
