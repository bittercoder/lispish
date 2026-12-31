using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (definterface Name member...).
/// </summary>
internal sealed class DefinterfaceForm() : DefinitionForm("definterface")
{
    protected override Evaluator.SpecialForm Describe() => new("(definterface Name member...)", "Makes a public .NET interface, which Name stands for in the current scope.")
    {
        CheckStatically = static (_, form) =>
        {
            Evaluator.DefinterfaceName(form);
            Evaluator.CheckInterfaceMembers(form);
        },
        Parts = [.. P.WithMembers("member", FormPart.Defines("name", DefinitionKind.Interface))]
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, evaluator.EvalDefinterface);
}
