namespace Lispish;

/// <summary>
/// (unknowns [module]) lists where a module's types are unknown, and the cheapest fix for each.
/// </summary>
internal sealed class UnknownsForm() : BuiltInForm("unknowns")
{
    protected override Evaluator.SpecialForm Describe() => new("(unknowns [module])", "Lists where types are unknown in a module, or without one in what is defined here, as dictionaries of :in, :what, :because and :fix. Those with a fix that can be worked out come first.")
    {
        CheckStatically = static (context, form) => Require(form, context.WrittenIn),
        Example = "(unknowns)",
        Parts = [FormPart.Data("[module]")],
        Arity = new(0, 1, "module")
    };

    private static void Require(List form, Environment env)
    {
        if (form.Count > 2 || form.Count == 2 && form[1] is not Symbol)
            throw Evaluator.BadForm("unknowns expects (unknowns [module])", form, env,
                form.Count == 2 ? form[1] : null, form.Count == 2 ? "this is not the name of a module" : null);
    }

    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list, context.WrittenIn);
        return Step.Value(context.Unknowns(list.Count == 2 ? (Symbol)list[1] : null));
    }
}
