namespace Lispish;

public partial class Evaluator
{
    // (format-code text) and (format-code text :width columns)
    private void DefineFormatting()
    {
        DefineFormatCode();
        DefineReadInterpolation();
    }

    // (%read-interpolation template) gives the control string for format, followed by the expressions for it.
    private void DefineReadInterpolation() => DefineBuiltin("%read-interpolation", args =>
    {
        if (args is not [StringValue template])
            throw new EvalException("%read-interpolation expects a string", default);
        try
        {
            var (control, expressions) = Parser.ParseInterpolation(template.Value);
            var result = List.Empty;
            for (var i = expressions.Count - 1; i >= 0; i--) result = List.Cons(expressions[i], result);
            return List.Cons(new StringValue(control), result, default);
        }
        catch (FormatException e)
        {
            throw new EvalException($"$: {e.Message}", default, e);
        }
    });

    private void DefineFormatCode() => DefineBuiltin("format-code", args =>
    {
        var width = args switch
        {
            [StringValue] => (int?)null,
            [StringValue, KeywordValue { Name: "width" }, IntValue { Value: > 0 and <= int.MaxValue } columns] =>
                (int)columns.Value,
            _ => throw new EvalException(
                "format-code expects (format-code text) or (format-code text :width columns)", default)
        };
        try
        {
            return new StringValue(Formatter.Format(((StringValue)args[0]).Value, width));
        }
        catch (ParseException e)
        {
            throw new EvalException($"format-code: {e.Message}", default, e);
        }
    },
            signature: "text [:width columns]", doc: "Gives the code in the text re-indented and tidied, keeping its comments and line breaks. With a width, lines longer than it are broken where the forms allow.");
}
