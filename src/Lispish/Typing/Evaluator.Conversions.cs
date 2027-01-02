namespace Lispish;

public sealed partial class Evaluator
{
    // A value that was converted and then refused is told as it arrived, as in "must be at least 5.0, but was 1.0".
    private static SExprBase AsChecked(SExprBase value, ImplicitConversion.Outcome? tried) =>
        tried is ImplicitConversion.Made made ? made.Value : value;

    // The way that a value would arrive, where the parameter does not let that way in. Nothing is converted.
    private static ImplicitConversion.Refused? Refusal(Admission admission, SExprBase value, TypeExpr type, bool fits)
    {
        Way way;
        // A keyword for an enum is converted, though the type takes it.
        if (fits) way = Converted(value, type) != value ? Way.Converted : Admission.WayOf(value, type);
        else if (ImplicitConversion.Exists(value, type) || Converted(value, type) != value) way = Way.Converted;
        else return null;
        return admission.Allows(way) ? null : new ImplicitConversion.Refused(way);
    }

    // Why a value that has a conversion could not be converted, or null where it has none.
    private static EvalException? Unconverted(string function, string subject, DeclaredParameter declared, SExprBase given,
        ImplicitConversion.Outcome? tried, SExprBase? written, SourcePosition at, int argument = -1)
    {
        var shown = Blame.ShownWithin(given, 60);
        var expected = Description(declared.Type) ?? declared.Written;
        var (title, what, hint) = tried switch
        {
            ImplicitConversion.Refused { Way: Way.Converted } =>
                ("Conversion refused", $"{shown} is {Blame.Describe(given)}, which {subject} does not convert",
                    given is IntValue or BigIntValue or ByteValue && declared.Type.ToString() == "Double"
                        ? $"Convert it yourself, as in (double {shown})."
                        : $"Give {Inference.Article(declared.Written)}, or change what {subject} lets in."),
            ImplicitConversion.Refused { Way: Way.Derived } =>
                ("Type refused", $"{shown} is {Blame.Describe(given)}, and {subject} takes no derived type",
                    $"Give a value that is exactly {Inference.Article(declared.Written)}, or let :derived in."),
            ImplicitConversion.Refused =>
                ("Type refused", $"{shown} is exactly {Inference.Article(declared.Written)}, and {subject} takes only what derives from it",
                    "Give a value of a derived type, or let :exact in."),
            ImplicitConversion.Inexact inexact when inexact.To == typeof(decimal) =>
                ("Number cannot be converted", $"{shown} is outside the range of a Decimal", "Give a smaller number."),
            ImplicitConversion.Inexact inexact =>
                ("Number cannot be converted", $"{shown} has no exact {inexact.To.Name}",
                    inexact.To == typeof(double)
                        ? $"To round it to the nearest Double, write (double {shown})."
                        : $"To round it to the nearest {inexact.To.Name}, write (cast {inexact.To.Name} {shown})."),
            ImplicitConversion.Ambiguous ambiguous =>
                ("Ambiguous conversion", $"{shown} could become {string.Join(" or ", ambiguous.Choices.Select(Inference.Article))}",
                    "Convert it yourself to the one you mean, as with double, decimal or cast."),
            ImplicitConversion.Failed failed =>
                ("Conversion failed",
                    $".NET could not convert {shown} to {Inference.Article(DotNet.NameOf(failed.To))}",
                    "Give a value that the conversion accepts."),
            _ => default
        };
        if (title is null) return null;

        var message = $"{function}: {subject} must be {expected}, but {what}";
        var position = written?.Position ?? default;
        var thrown = (tried as ImplicitConversion.Failed)?.Thrown;
        if (argument >= 0)
            return EvalException.Blaming(message, new Blame(argument, function, expected, given)
            {
                Fault = (title, what),
                Hint = hint
            }, thrown);
        return new EvalException(message, position.IsKnown ? position : at, thrown)
        {
            Explain = _ => new Diagnostic(title)
            {
                Primary = new Label(default, what),
                Secondary = declared.At.IsKnown ? [new Label(declared.At, $"{subject} is declared here")] : [],
                Text = message,
                Hint = hint
            }
        };
    }
}
