using System.Globalization;
using System.Text.RegularExpressions;

namespace Lispish;

// Checks of arguments that the core library hands on to .NET, whose own complaints are about its parameters. Each is
// called with the name of the form the reader wrote.
public sealed partial class Evaluator
{
    private void DefineArgumentChecks()
    {
        DefineBuiltin("%function?", args => Boolean(IsCallable(args[0])));
        DefineBuiltin("%lookup?", args => Boolean(IsLookup(Unheld(args[0]))));
        // What a loop is over, checked where the macro has put it, so that the error is at what was written.
        DefineBuiltin("%walkable", args => IsSeqable(args[0])
            ? args[0]
            : throw EvalException.Blaming($"{Name(args[1])}: expected a collection, got {args[0].ToSyntax()}",
                new Blame(0, Name(args[1]), "a collection", args[0]) { Sort = "form" }));
        DefineBuiltin("%count-of", args => args[0] is ByteValue or IntValue or BigIntValue or RatioValue
                or DecimalValue or FloatValue or DoubleValue
            ? args[0]
            : throw EvalException.Blaming($"{Name(args[1])}: expected a number, got {args[0].ToSyntax()}",
                new Blame(0, Name(args[1]), "a number", args[0]) { Sort = "form" }));
        DefineBuiltin("%delay", args => args[0] switch
        {
            IntValue { Value: >= -1 and <= int.MaxValue } or DotNetObject { Value: TimeSpan } => args[0],
            _ => throw EvalException.Blaming(
                $"delay-async: expected a number of milliseconds, 0 or more, got {args[0].ToSyntax()}",
                new Blame(0, "delay-async", "a number of milliseconds, 0 or more", args[0]) { Sort = "form" })
        });
        DefineBuiltin("%width", args =>
        {
            if (args[1] is IntValue { Value: >= 0 and <= int.MaxValue }) return args[1];
            var name = Name(args[0]);
            throw EvalException.Blaming($"{name}: expected a width of 0 or more, got {args[1].ToSyntax()}",
                new Blame(1, name, "a width, which is an Integer, 0 or more", args[1]));
        });
        DefineBuiltin("%fmt-directive", args => throw new EvalException(
            "fstr: :fmt takes a format string and a value", default)
        {
            Details = new Diagnostic("Bad directive")
            {
                Primary = new Label(default, ":fmt takes a format string and a value"),
                Hint = "Write it as (:fmt \"N2\" total)."
            }
        });
        DefineBuiltin("%format-failed", args => throw FormatFailed(args[0], args[1], args[2]));

        static string Name(SExprBase text) => ((StringValue)text).Value;
    }

    [GeneratedRegex(@"(?<!\{)(?:\{\{)*\{(\d+)")]
    private static partial Regex Placeholder();

    // String.Format says only that an index is out of range, or that the string was not in a correct format.
    private static EvalException FormatFailed(SExprBase control, SExprBase given, SExprBase caught)
    {
        var text = control is StringValue s ? s.Value : control.ToSyntax();
        var count = given is IntValue i ? (int)i.Value : 0;
        var missing = Placeholder().Matches(text)
            .Select(m => int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var index) ? index : 0)
            .Where(index => index >= count).Select(index => (int?)index).FirstOrDefault();
        var (title, what, hint) = missing is { } number
            ? ("Missing format argument",
                $"{{{number}}} has no argument, as format was given {count}",
                $"The arguments are numbered from 0, so give {number + 1} of them, or change {{{number}}}.")
            : ("Bad format string",
                $"{control.ToSyntax()} is not a format string",
                "An argument is written {0}, and a brace to be shown is written twice, as {{ or }}.");
        return new EvalException($"format: {what}", default, (caught as DotNetObject)?.Value as Exception)
        {
            Details = new Diagnostic(title) { Primary = new Label(default, what), Hint = hint }
        };
    }
}
