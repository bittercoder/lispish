using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defrecord name (field...)).
/// </summary>
internal sealed class DefrecordForm() : KernelForm("defrecord")
{
    protected override Evaluator.SpecialForm Describe() => new("(defrecord name (field...))", "Binds a constructor (name), a predicate (name?) and an accessor for each field (name-field).")
    {
        Example = "(defrecord book (title author))",
        WrittenParts = ["name", "field", "fields"],
        Fits = static f => f.Length == 3 && f[1] is Symbol && f[2] is List,
        Parts = [FormPart.Defines("name", DefinitionKind.Record), FormPart.Data("list of fields")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(evaluator.EvalDefrecord(form, env));
    }
}
