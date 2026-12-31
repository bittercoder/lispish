using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (async-lambda (parameter...) body...) makes a function that can await.
/// </summary>
internal sealed class AsyncLambdaForm() : KernelForm("async-lambda")
{
    protected override Evaluator.SpecialForm Describe() => new("(async-lambda [parameter...] body...)", "Makes a function that can await, and gives a task when called.")
    {
        Check = static (context, form) => OldForms.RefuseHead(form, context),
        CheckStatically = static (context, form) => Lambdas.Make(Reach(context).Item1, form, context.WrittenIn, running: false),
        Example = "(async-lambda [ms] (delay-async ms))",
        WrittenParts = ["parameter", "parameters", "body"],
        Fits = static f => f.Length >= 3 && Evaluator.IsSymbolList(f[1]),
        Parts = [P.Parameters("list of parameters"), P.Deferred("body...")],
        MakesFunction = true
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(evaluator.AsyncFunction((ClosureValue)Lambdas.Make(evaluator, form, env)));
    }
}
