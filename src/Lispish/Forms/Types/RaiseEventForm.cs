using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (raise-event object Name argument...), in a method of a class made by defclass, raises the event of object.
/// </summary>
internal sealed class RaiseEventForm() : KernelForm("raise-event")
{
    protected override Evaluator.SpecialForm Describe() => new("(raise-event object Name argument...)", "In a method of a class made by defclass, raises the event Name of object.")
    {
        Parts = [P.Value("object"), FormPart.Data("name of the event"), P.Argument("[argument...]")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var env = Reach(context).Item2;
        if (form.Count < 3 || form[2] is not Symbol { Package: null } name)
            throw Evaluator.WithClauseWords(
                new EvalException("raise-event expects (raise-event object Name argument...)", form.Position), form, env);

        var type = ClassMethods.Enclosing(form, env, "raise-event");
        var target = context.Eval(form[1]);
        var args = form.Rest.Rest.Rest.Select(a => context.EvalArgument(a)).ToArray();
        try
        {
            return Step.Value(DotNet.RaiseEvent(type, target, name.Name, args));
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }
    }
}
