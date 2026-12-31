namespace Lispish;

/// <summary>
/// (deftype Name "doc" type).
/// </summary>
internal sealed class DeftypeForm() : DefinitionForm("deftype")
{
    protected override Evaluator.SpecialForm Describe() => new("(deftype Name \"doc\" type)", "Makes Name stand for a type, such as a shape or a bounded number, wherever a type is written.")
    {
        CheckStatically = static (_, form) => TypeSyntax.Read(Evaluator.ReadDeftype(form).Type),
        Example = "(deftype Address {:street String :city String})",
        Parts = [FormPart.Defines("name", DefinitionKind.TypeAlias), FormPart.Data("[rest...]")],
        Arity = new(2, 3, "name", "type")
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, evaluator.EvalDeftype);
}
