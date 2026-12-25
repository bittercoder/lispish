using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (base .Method object argument...), in a method of a class made by defclass, calls the base class's method.
/// </summary>
internal sealed class BaseForm() : KernelForm("base")
{
    protected override Evaluator.SpecialForm Describe() => new("(base .Method object argument...)", "In a method of a class made by defclass, calls the base class's method.")
    {
        Parts = [FormPart.Data(".Method"), P.Argument("object"), P.Argument("[argument...]")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var env = Reach(context).Item2;
        if (form.Count < 3 || form[1] is not Symbol { Package: null } method || !DotNet.IsMemberName(method.Name))
            throw Evaluator.WithClauseWords(new EvalException("base expects (base .Method object argument...)", form.Position), form, env);

        var type = ClassMethods.Enclosing(form, env, "base");
        var args = form.Rest.Rest.Select(a => context.EvalArgument(a)).ToArray();
        try
        {
            return Step.Value(DotNet.CallBase(type, method.Name[1..], args));
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }
    }
}
