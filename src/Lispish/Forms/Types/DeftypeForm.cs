namespace Lispish;

/// <summary>
/// (deftype Name "doc" type).
/// </summary>
internal sealed class DeftypeForm() : DefinitionForm("deftype")
{
    protected override Evaluator.SpecialForm Describe() => new("(deftype Name \"doc\"? :distinct? type)", "Makes Name stand for a type, such as a shape or a bounded number, wherever a type is written. With :distinct it makes a type of its own, whose values (Name x) makes and (:value v) reads. A Name that starts with % stays in the module that declares it.")
    {
        CheckStatically = static (_, form) => TypeSyntax.Read(Evaluator.ReadDeftype(form).Type),
        Example = "(deftype Address {:street String :city String})",
        Parts = [FormPart.Defines("name", DefinitionKind.Class), FormPart.Data("[rest...]")],
        Arity = new(2, 4, "name", "type"),
        Types = ["type"]
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, evaluator.EvalDeftype);
}
