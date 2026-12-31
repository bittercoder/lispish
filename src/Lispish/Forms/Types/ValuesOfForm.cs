using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (values-of type) lists the values of an enum or a set of values, each as a vector of the value and its description.
/// </summary>
internal sealed class ValuesOfForm() : BuiltInForm("values-of")
{
    protected override Evaluator.SpecialForm Describe() => new("(values-of type)", "Lists the values of an enum, or of a type such as (one-of :light :dark), in the order declared, each a vector of the value and its description, or nil.", "type")
    {
        CheckStatically = static (context, form) =>
        {
            if (form.Count != 2) throw Evaluator.BadForm(Usage, form, context.WrittenIn, null, null);
        },
        Example = "(values-of System.DayOfWeek)",
        Parts = [P.NameOrValue("type")],
        Arity = new(1, 1, "type")
    };

    private const string Usage = "values-of expects (values-of type)";

    public override Step Evaluate(EvalContext context, List list)
    {
        if (list.Count != 2) throw context.BadForm(Usage, list);
        var written = list[1];
        var values = context.ValuesOf(written)
                     ?? throw new EvalException($"values-of: {written.ToSyntax()} has no set of values", written.Position);
        return Step.Value(new List([.. values.Select(v =>
            (SExprBase)new VectorValue([v.Value, v.Description is null ? NilValue.Instance : new StringValue(v.Description)]))]));
    }
}
