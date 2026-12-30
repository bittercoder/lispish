using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (lambda (parameter...) body...) makes a function over the current scope.
/// </summary>
internal sealed class LambdaForm() : KernelForm("lambda")
{
    protected override Evaluator.SpecialForm Describe() => new("(lambda [parameter...] [doc] body...)", "Makes a function over the current scope. A string before more body forms is its doc.")
    {
        Check = static (context, form) => OldForms.RefuseHead(form, context),
        CheckStatically = static (context, form) => Lambdas.Make(Reach(context).Item1, form, context.WrittenIn, running: false),
        Example = "(lambda [x] (+ x 1))",
        WrittenParts = ["parameter", "parameters", "body"],
        Fits = static f => f.Length >= 3 && Evaluator.IsSymbolList(f[1]),
        Parts = [P.Parameters("list of parameters"), P.Deferred("body...")],
        MakesFunction = true
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Lambdas.Make(evaluator, form, env));
    }
}
