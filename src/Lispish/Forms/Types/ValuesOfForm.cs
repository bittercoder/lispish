using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (values-of type) lists the values of an enum or a set of values, each as a vector of the value and its description.
/// </summary>
internal sealed class ValuesOfForm() : BuiltInForm("values-of")
{
    protected override Evaluator.SpecialForm Describe() => new("(values-of type)", "Lists the values of an enum, or of a type such as (one-of :light :dark), in the order declared, each a vector of the value and its description, or nil.", "type")
    {
        CheckStatically = static (context, form) => Require(form, context.WrittenIn),
        Example = "(values-of (one-of :light :dark))",
        Parts = [P.Type("type")],
        Arity = new(1, 1, "type")
    };

    private static void Require(List form, Environment env)
    {
        if (form.Count != 2) throw Evaluator.BadForm("values-of expects (values-of type)", form, env, null, null);
    }

    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list, context.WrittenIn);
        var written = list[1];
        var (type, scope) = context.TypeWritten(written);
        var values = context.ValuesOf(type, scope)
                     ?? throw new EvalException($"values-of: {written.ToSyntax()} has no set of values", written.Position)
                     {
                         Explain = _ => new Diagnostic("No set of values")
                         {
                             Primary = new Label(default, "this type does not list its values"),
                             Hint = "Give an enum, or a set such as (one-of :light :dark)."
                         }
                     };
        return Step.Value(new List([.. values.Select(v =>
            (SExprBase)new VectorValue([v.Value, v.Description is null ? NilValue.Instance : new StringValue(v.Description)]))]));
    }
}
