namespace Lispish;

/// <summary>
/// (defrecord name [field...]).
/// </summary>
internal sealed class DefrecordForm() : DefinitionForm("defrecord")
{
    protected override Evaluator.SpecialForm Describe() => new("(defrecord name [field...])", "Binds a constructor (name), a predicate (name?) and an accessor for each field (name-field).")
    {
        CheckStatically = static (context, form) => Evaluator.ReadDefrecord(form, context.WrittenIn),
        Example = "(defrecord book [title author])",
        WrittenParts = ["name", "field", "fields"],
        Fits = static f => f.Length == 3 && f[1] is Symbol && f[2] is List or VectorValue,
        Parts = [FormPart.Defines("name", DefinitionKind.Record), FormPart.Data("vector of fields")]
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        evaluator.EvalDefrecord(form, env);
}
