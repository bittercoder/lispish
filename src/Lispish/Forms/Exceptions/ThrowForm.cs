using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (throw exception) throws a .NET exception, which keeps its identity for whatever catches it.
/// </summary>
internal sealed class ThrowForm() : KernelForm("throw")
{
    protected override Evaluator.SpecialForm Describe() => new("(throw exception)", "Throws an exception.")
    {
        CheckStatically = static (context, form) => Check(form, context.WrittenIn),
        Example = "(throw (new System.InvalidOperationException \"no stock\"))",
        WrittenParts = ["exception"],
        Parts = [P.Value("exception")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        Check(form, env);

        var value = context.Eval(form[1]);
        var raised = value switch
        {
            // An error from Lispish that was caught goes on as it was.
            DotNetObject { Value: EvalException error } => error.Again(form.Position),
            DotNetObject { Value: Exception exception } =>
                new EvalException(exception.Message, form.Position, exception),
            _ => new EvalException($"throw expects an exception, got {value.ToSyntax()}", form.Position)
        };
        // One that was caught and is thrown again is still about where it happened.
        if (value is DotNetObject { Value: not EvalException and Exception }) raised.Deliberate = true;
        throw evaluator.Observed(form, raised);
    }

    private static void Check(List form, Environment env)
    {
        if (form.Count != 2) throw Evaluator.BadForm("throw expects (throw exception)", form, env);
    }
}
