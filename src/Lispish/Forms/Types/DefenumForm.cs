using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defenum Name "doc" value...).
/// </summary>
internal sealed class DefenumForm() : DefinitionForm("defenum")
{
    protected override Evaluator.SpecialForm Describe() => new("(defenum Name \"doc\" value...)", "Makes a .NET enum, which Name stands for. A value is a keyword, or (keyword \"description\"), and is written as that keyword wherever a Name is asked for.")
    {
        CheckStatically = static (_, form) => Evaluator.ReadDefenum(form),
        Example = "(defenum Colour :red (:green \"go\"))",
        Parts = [FormPart.Defines("name", DefinitionKind.Class), P.Meta, FormPart.Data("[rest...]")],
        Arity = new(2, int.MaxValue, "name", "values")
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, evaluator.EvalDefenum);
}
