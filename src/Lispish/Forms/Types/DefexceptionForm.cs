namespace Lispish;

/// <summary>
/// (defexception Name [:base Type] [field...]).
/// </summary>
internal sealed class DefexceptionForm() : DefinitionForm("defexception")
{
    protected override Evaluator.SpecialForm Describe() => new("(defexception Name [:base Type] [field...])", "Makes a .NET exception class, which Name stands for. A field is a name, or (name Type). With no :base it derives from System.Exception.", "Type")
    {
        CheckStatically = static (_, form) => Evaluator.ReadDefexception(form),
        Parts = [FormPart.Defines("name", DefinitionKind.Class), FormPart.Data("[rest...]")],
        Arity = new(2, 4, "name", "vector of fields")
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, evaluator.EvalDefexception);
}
