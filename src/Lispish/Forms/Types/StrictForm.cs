namespace Lispish;

/// <summary>(strict), which (language :types :strict) replaced.</summary>
internal sealed class StrictForm() : BuiltInForm("strict")
{
    protected override Evaluator.SpecialForm Describe() => new("(strict)",
        "The old way to ask for strict mode. Write (language :types :strict).")
    {
        Check = static (context, form) => OldForms.RefuseHead(form, context),
        Example = "(strict)",
        Parts = [],
        Arity = Evaluator.Arity.Unchecked
    };

    public override Step Evaluate(EvalContext context, List list)
    {
        OldForms.RefuseHead(list, context);
        return Step.Value(NilValue.Instance);
    }
}

/// <summary>(strict-check [module]) gives what strict mode would report, before it is turned on.</summary>
internal sealed class StrictCheckForm() : BuiltInForm("strict-check")
{
    protected override Evaluator.SpecialForm Describe() => new("(strict-check [module])",
        "Gives what strict mode would report of a loaded module, or without one of what is defined here, as dictionaries of :line, :title, :message and :hint, and :file where it is in one.")
    {
        CheckStatically = static (context, form) => Require(form, context.WrittenIn),
        Example = "(strict-check)",
        Parts = [FormPart.Data("[module]")],
        Arity = new(0, 1, "module")
    };

    private static void Require(List form, Environment env)
    {
        if (form.Count > 2 || form.Count == 2 && form[1] is not Symbol)
            throw Evaluator.BadForm("strict-check expects (strict-check [module])", form, env,
                form.Count == 2 ? form[1] : null, form.Count == 2 ? "this is not the name of a module" : null);
    }

    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list, context.WrittenIn);
        return Step.Value(context.StrictCheck(list.Count == 2 ? (Symbol)list[1] : null, list.Position));
    }
}
