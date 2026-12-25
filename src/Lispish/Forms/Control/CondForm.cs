namespace Lispish;

/// <summary>
/// (cond test result...) evaluates the tests in turn and carries on with the result paired with the first true one. If none
/// is true the answer is nil.
/// </summary>
internal sealed class CondForm() : WaitingForm("cond")
{
    protected override Evaluator.SpecialForm Describe() => new("(cond test result...)", "Evaluates the result of the first test that is true, and gives nil if none is.")
    {
        CheckStatically = static (form, scope) => Check(form, scope),
        Redefinable = Redefinition.ByModuleMacro,
        Example = "(cond (> x 0) :more true :none)",
        Parts = [FormPart.Code("[test and result...]")],
        Arity = Evaluator.Arity.Unchecked,
        Layout = FormLayout.Pairs
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var env = Reach(context).Item2;
        Check(form, env);
        for (var clause = form.Rest; !clause.IsEmpty; clause = clause.Rest.Rest)
            if (Evaluator.IsTruthy(context.Eval(clause.First))) return context.Tail(clause.Rest.First);
        return context.Tail(NilValue.Instance);
    }

    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        Check(form, env);
        return Test(form.Rest, env, ref progress);
    }

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        var clause = (List)progress.State!;
        return Evaluator.IsTruthy(value)
            ? Wait.Tail(clause.Rest.First, env)
            : Test(clause.Rest.Rest, env, ref progress);
    }

    private static Wait Test(List clauses, Environment env, ref Progress progress)
    {
        if (clauses.IsEmpty) return Wait.Tail(NilValue.Instance, env);
        progress.State = clauses;
        return Wait.For(clauses.First, env);
    }

    private static void Check(List form, Environment env)
    {
        if (form.Count % 2 == 0) throw Evaluator.BadCond(form, env);
    }
}
