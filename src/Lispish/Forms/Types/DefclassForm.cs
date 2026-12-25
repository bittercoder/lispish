using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defclass Name option... member...).
/// </summary>
internal sealed class DefclassForm() : DefinitionForm("defclass")
{
    protected override Evaluator.SpecialForm Describe() => new("(defclass Name option... member...)", "Makes a public .NET class, which Name stands for in the current scope. Methods run their bodies as functions.")
    {
        Redefinable = Redefinition.ByModuleMacro,
        Parts = [.. P.WithMembers("more", FormPart.Defines("name", DefinitionKind.Class))]
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, evaluator.EvalDefclass);
}
