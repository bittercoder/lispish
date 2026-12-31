namespace Lispish;

/// <summary>
/// (strict) puts the file that it is written in into strict mode. It only says what <c>lispish check</c> and an editor
/// ask of the file, and does nothing as the program runs.
/// </summary>
internal sealed class StrictForm() : BuiltInForm("strict")
{
    protected override Evaluator.SpecialForm Describe() => new("(strict)",
        "Puts this file into strict mode: results are declared or worked out, a value of unknown type is not given to a typed parameter without expect or matches?, and a match covers every case. check and the editor report what does not; running does the same as before.")
    {
        CheckStatically = static (context, form) => Require(form, context.WrittenIn),
        Example = "(strict)",
        Parts = [],
        Arity = new(0, 0, "")
    };

    private static void Require(List form, Environment env)
    {
        if (form.Count != 1)
            throw Evaluator.BadForm("strict expects (strict)", form, env, form[1], "strict takes nothing");
    }

    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list, context.WrittenIn);
        context.RequireTopLevel(list);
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
