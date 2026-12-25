using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defmethod name (parameter...) body...).
/// </summary>
internal sealed class DefmethodForm() : KernelForm("defmethod")
{
    protected override Evaluator.SpecialForm Describe() => new("(defmethod name (parameter...) body...)", "Adds a method to a generic function. A parameter is a name, or (name type) to specialise it.")
    {
        Redefinable = Redefinition.ByModuleMacro,
        Parts = [FormPart.Defines("name", DefinitionKind.Method), P.NameList("list of parameters"), P.Deferred("body...")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Evaluator.Reading(form, env, Evaluator.EvalDefmethod));
    }
}
