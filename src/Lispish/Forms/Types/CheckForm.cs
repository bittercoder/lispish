using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (check form) gives what lispish check would report of a form, as data, and does not run it.
/// </summary>
internal sealed class CheckForm() : BuiltInForm("check")
{
    protected override Evaluator.SpecialForm Describe() => new("(check form)", "Gives what lispish check would report of a form, as a list with a dictionary of :title, :message, :hint and :meant for each. The form is not run.")
    {
        CheckStatically = static (context, form) => Require(form, context.WrittenIn),
        Example = "(check (swap! total))",
        Parts = [FormPart.Data("[form]")],
        Arity = new(1, 1, "form")
    };

    private static void Require(List form, Environment env)
    {
        if (form.Count != 2) throw Evaluator.BadForm("check expects (check form)", form, env, null, null);
    }

    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list, context.WrittenIn);
        return Step.Value(context.Check(list[1]));
    }
}
