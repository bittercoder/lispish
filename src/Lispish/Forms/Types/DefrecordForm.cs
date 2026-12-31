using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defrecord name [field...]).
/// </summary>
internal sealed class DefrecordForm() : DefinitionForm("defrecord")
{
    protected override Evaluator.SpecialForm Describe() => new("(defrecord name \"doc\"? :struct? [field...] (:members member...)?)", "Makes a record type, binding a constructor (name) and a predicate (name?). A field is read as (:field record), and (field :type T) is checked.")
    {
        CheckStatically = static (context, form) => Evaluator.ReadDefrecord(form, context.WrittenIn),
        Example = "(defrecord book [title (pages :type Integer)])",
        WrittenParts = ["name", "field", "fields"],
        Fits = static f => f.Length >= 3 && f[1] is Symbol && f[2] is List or VectorValue or KeywordValue or StringValue,
        Parts = [FormPart.Defines("name", DefinitionKind.Record), P.Docstring, P.Meta, FormPart.Data("vector of fields"), FormPart.Data("[vector of fields after :struct]"), P.AnyClause(":members", P.Method)],
        Arity = new(2, int.MaxValue, "name", "vector of fields")
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        evaluator.EvalDefrecord(form, env);
}
