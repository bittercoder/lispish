using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defmethod name [parameter...] body...).
/// </summary>
internal sealed class DefmethodForm() : DefinitionForm("defmethod")
{
    protected override Evaluator.SpecialForm Describe() => new("(defmethod name [parameter...] body...)", "Adds a method to a generic function. A parameter is a name, or (name type) to specialise it.")
    {
        CheckStatically = static (_, form) => Evaluator.ReadDefmethod(form),
        Parts = [FormPart.Defines("name", DefinitionKind.Method), P.NameList("vector of parameters"), P.Deferred("body...")]
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, evaluator.EvalDefmethod);
}
