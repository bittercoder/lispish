namespace Lispish;

public partial class Evaluator
{
    // (format-code text) and (format-code text :width columns)
    private void DefineFormatting() => DefineBuiltin("format-code", args =>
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
    });
}
