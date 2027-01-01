using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defunion-types Name Type...).
/// </summary>
internal sealed class DefunionTypesForm() : DefinitionForm("defunion-types")
{
    protected override Evaluator.SpecialForm Describe() => new("(defunion-types Name Type...)", "Makes a union of .NET types, which needs .NET 11 or later.", "Type")
    {
        CheckStatically = static (_, form) => Evaluator.ReadDefunionTypes(form),
        Parts = [FormPart.Data("[name]"), P.AnyClause(":members", P.Method), FormPart.Data("[type...]")],
        Arity = Evaluator.Arity.Unchecked
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        evaluator.EvalDefunionTypes(form, env);
}
