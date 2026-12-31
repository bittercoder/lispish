using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (reify clause...) makes one object of a class that has no name, whose methods see the variables around it.
/// </summary>
internal sealed class ReifyForm() : WaitingForm("reify")
{
    protected override Evaluator.SpecialForm Describe() => new("(reify clause...)", "Makes one object of a class that has no name, whose methods see the variables around it.")
    {
        Parts = [.. P.ReifyParts],
        Arity = Evaluator.Arity.Unchecked,
        CheckStatically = static (_, form) => Evaluator.CheckObjectMembers(form)
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Evaluator.Reading(form, env, evaluator.EvalReify));
    }

    // The base class's constructor is given what is written for it, waited for here, as the form is what its class is
    // made for. The class is made first, so that a reify that cannot be made waits for nothing.
    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        evaluator.RefuseAwaits(form, Descriptor, env);
        var made = Evaluator.Reading(form, env, evaluator.ReifiedClass);
        var reifying = new Reifying(made, Evaluator.ReifyArguments(form).ToArray());
        progress.State = reifying;
        return Next(evaluator, form, reifying, env);
    }

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        var reifying = (Reifying)progress.State!;
        reifying.Given.Add(value);
        return Next(evaluator, form, reifying, env);
    }

    private static Wait Next(Evaluator evaluator, List form, Reifying reifying, Environment env) =>
        reifying.Given.Count < reifying.Arguments.Length
            ? Wait.Argument(reifying.Arguments[reifying.Given.Count], env)
            : Wait.Value(Evaluator.Reading(form, env,
                (written, scope) => evaluator.Instantiate(written, scope, reifying.Made, reifying.Given)));

    private sealed class Reifying(Evaluator.Reified made, SExprBase[] arguments)
    {
        public Evaluator.Reified Made => made;
        public SExprBase[] Arguments => arguments;
        public System.Collections.Generic.List<SExprBase> Given { get; } = [];
    }
}
