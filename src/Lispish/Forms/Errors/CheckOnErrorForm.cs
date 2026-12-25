using System.Runtime.ExceptionServices;
using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (check-on-error parameter test expected expression) gives the expression's value. If that fails and the test is false, the
/// argument is blamed instead, unless .NET threw an exception. The test is only evaluated after a failure, and try costs
/// more than this where nothing fails.
/// </summary>
internal sealed class CheckOnErrorForm() : WaitingForm("check-on-error")
{
    protected override Evaluator.SpecialForm Describe() => new("(check-on-error parameter test expected expression)", "Gives the value of the expression. If that fails and the test is false, the argument is blamed instead.")
    {
        Parts = [FormPart.Data("parameter"), FormPart.Code("test"), FormPart.Code("expected text"), FormPart.Code("expression")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        if (form.Count != 5)
            throw new EvalException(
                "check-on-error expects (check-on-error parameter test expected expression)", form.Position);
        try
        {
            return Step.Value(context.Eval(form[4]));
        }
        // An error that .NET threw is left as it is, to be caught by its type.
        catch (EvalException e) when (e.InnerException is null)
        {
            if (Evaluator.IsTruthy(context.Eval(form[2]))) throw;
            return Step.Value(BlameArgument(evaluator, form, context.Eval(form[3]), env));
        }
    }

    public override bool Waits(List form) => form.Count == 5;

    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        return Wait.For(form[4], env);
    }

    // The state is null while the expression is waited for, and once it has failed says how far the blaming has got.
    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        if (progress.State is not Failing failing) return Wait.Value(value);
        if (failing.Tested) return Wait.Value(BlameArgument(evaluator, form, value, env));
        if (Evaluator.IsTruthy(value)) ExceptionDispatchInfo.Throw(failing.Error);
        failing.Tested = true;
        return Wait.For(form[3], env);
    }

    public override bool Handles(in Progress progress) => progress.State is null;

    public override Wait Caught(
        Evaluator evaluator, List form, Exception error, ref Environment env, ref Progress progress)
    {
        if (error is not EvalException { InnerException: null } failed)
            return base.Caught(evaluator, form, error, ref env, ref progress);
        progress.State = new Failing(failed);
        return Wait.For(form[2], env);
    }

    private sealed class Failing(EvalException error)
    {
        public EvalException Error => error;
        public bool Tested;
    }

    // What is raised once the test has failed too. It throws here rather than where the error was caught, so that the
    // stack says where.
    private static SExprBase BlameArgument(Evaluator evaluator, List form, SExprBase expected, Environment env) =>
        throw evaluator.Observed(form,
            Blaming.Blame(new Raised { Expected = (expected as StringValue)?.Value }, form[1], env).Error(form.Position));
}
