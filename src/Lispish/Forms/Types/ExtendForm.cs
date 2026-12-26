using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (extend type protocol (function [parameter...] body...)...).
/// </summary>
internal sealed class ExtendForm() : DefinitionForm("extend")
{
    protected override Evaluator.SpecialForm Describe() => new("(extend type protocol (function [parameter...] body...)...)", "Adds methods of a protocol's functions, specialised on the first parameter, for a type.", "type")
    {
        CheckStatically = static (_, form) => Evaluator.RequireExtendParts(form),
        Parts = [FormPart.Data("type"), P.Value("protocol"), P.Group("[method...]", FormPart.Data("name"), P.Parameters("vector of parameters"), P.Deferred("[body...]"))]
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, evaluator.EvalExtend);
}
