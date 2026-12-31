namespace Lispish;

/// <summary>
/// (infer expression) gives the type that an expression would give, and does not run it.
/// </summary>
internal sealed class InferForm() : BuiltInForm("infer")
{
    protected override Evaluator.SpecialForm Describe() => new("(infer expression)", "Gives the type an expression would give, as a dictionary of :type, :knowledge and, where it is not known, :because. The expression is not run.")
    {
        CheckStatically = static (context, form) => Require(form, context.WrittenIn),
        Example = "(infer [1 2 3])",
        Parts = [FormPart.Data("[expression]")],
        Arity = new(1, 1, "expression")
    };

    private static void Require(List form, Environment env)
    {
        if (form.Count != 2) throw Evaluator.BadForm("infer expects (infer expression)", form, env, null, null);
    }

    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list, context.WrittenIn);
        return Step.Value(context.Infer(list[1]));
    }
}
