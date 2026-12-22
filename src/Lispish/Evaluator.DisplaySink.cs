namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>Where a display that a program makes while it runs (see <c>display!</c>) goes, which a host sets to draw it. May be called from any thread.</summary>
    public Action<Display>? DisplaySink { get; set; }

    private void DefineDisplaySink() => DefineBuiltin("display!", args =>
    {
        if (args.Count != 1) throw new EvalException("display! takes a value", default);
        var display = DisplayOf(args[0]) ?? new Display([KeyValuePair.Create("text/plain", args[0] is StringValue text ? text.Value : args[0].ToSyntax())], null);
        if (DisplaySink is { } sink) sink(display);
        else Console.WriteLine(display.PlainText);
        return NilValue.Instance;
    },
        signature: "value", doc: "Shows the value now, as a result would be: where it is displayable as its richest form, and with the id that update-display gave it, which replaces the display that had the same id. It goes to the host's display sink, or is printed as text where there is none. Gives nil.");
}
