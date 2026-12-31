using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (fn [parameter...] body...) makes a function over the current scope.
/// </summary>
internal sealed class FnForm() : KernelForm("fn")
{
    protected override Evaluator.SpecialForm Describe() => new("(fn [parameter...] [doc] [:returns type] body...)", "Makes a function over the current scope. A string before more body forms is its doc.")
    {
        CheckStatically = static (context, form) => Lambdas.Make(Reach(context).Item1, form, context.WrittenIn, running: false),
        Example = "(fn [x] (+ x 1))",
        WrittenParts = ["parameter", "parameters", "body"],
        Fits = static f => f.Length >= 3 && Evaluator.IsSymbolList(f[1]),
        Parts = [P.Parameters("vector of parameters"), P.Option(":returns"), P.Deferred("body...")],
        MakesFunction = true
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Lambdas.Make(evaluator, form, env));
    }
}
