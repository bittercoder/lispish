using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (fn-async [parameter...] body...) makes a function that can await.
/// </summary>
internal sealed class FnAsyncForm() : KernelForm("fn-async")
{
    protected override Evaluator.SpecialForm Describe() => new("(fn-async [parameter...] body...)", "Makes a function that can await, and gives a task when called.")
    {
        CheckStatically = static (context, form) => Lambdas.Make(Reach(context).Item1, form, context.WrittenIn, running: false),
        Example = "(fn-async [ms] (delay-async ms))",
        WrittenParts = ["parameter", "parameters", "body"],
        Fits = static f => f.Length >= 3 && Evaluator.IsSymbolList(f[1]),
        Parts = [P.Parameters("vector of parameters"), P.Deferred("body...")],
        MakesFunction = true
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(evaluator.AsyncFunction((ClosureValue)Lambdas.Make(evaluator, form, env)));
    }
}
