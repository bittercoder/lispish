namespace Lispish;

public sealed partial class Evaluator
{
    // A value that was converted and then refused is told as it arrived, as in "must be at least 5.0, but was 1.0".
    private static SExprBase AsChecked(SExprBase value, TypeExpr wanted) =>
        !Admit.Accepts(value, wanted) && ImplicitConversion.Of(value, wanted) is ImplicitConversion.Made made
            ? made.Value
            : value;

    // Why a value that has a conversion could not be converted, or null where it has none.
    private static EvalException? Unconverted(string function, string subject, DeclaredParameter declared, SExprBase given,
        SExprBase? written, SourcePosition at, int argument = -1)
    {
        var shown = Blame.ShownWithin(given, 60);
        var expected = Description(declared.Type) ?? declared.Written;
        var (title, what, hint) = ImplicitConversion.Of(given, declared.Type) switch
        {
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
        if (argument >= 0)
            return EvalException.Blaming(message, new Blame(argument, function, expected, given)
            {
                Fault = (title, what),
                Hint = hint
            });
        var thrown = (ImplicitConversion.Of(given, declared.Type) as ImplicitConversion.Failed)?.Thrown;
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
