namespace Lispish;

/// <summary>
/// (language [:types mode]) says how the file that it is written in is judged by <c>lispish check</c> and an editor. It
/// does nothing as the program runs.
/// </summary>
internal sealed class LanguageForm() : BuiltInForm("language")
{
    protected override Evaluator.SpecialForm Describe() => new("(language [:types mode])",
        "Settings for this file, written before any other form. With :types :strict, results are declared or worked out, a value of unknown type is not given to a typed parameter without expect or matches?, and a match covers every case; check and the editor report what does not. :types :loose, the default, asks none of that. It overrides the project's (:language ...). Running does the same either way.")
    {
        CheckStatically = static (_, form) => Require(form),
        Example = "(language :types :strict)",
        Parts = [FormPart.Data("[:types mode]") with { IsBody = true }],
        Arity = Evaluator.Arity.Unchecked
    };

    private static void Require(List form)
    {
        if (LanguageClause.Wrong(form) is { } wrong) throw wrong;
    }

    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list);
        context.RequireLanguagePlace(list);
        return Step.Value(NilValue.Instance);
    }
}

/// <summary>(strict), which (language :types :strict) replaced.</summary>
internal sealed class StrictForm() : BuiltInForm("strict")
{
    protected override Evaluator.SpecialForm Describe() => new("(strict)",
        "The old way to ask for strict mode. Write (language :types :strict).")
    {
        Check = static (context, form) => OldForms.RefuseHead(form, context),
        Example = "(language :types :strict)",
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
