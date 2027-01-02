namespace Lispish;

public sealed partial class Evaluator
{
    // A value that was converted and then refused is told as it arrived, as in "must be at least 5.0, but was 1.0".
    private static SExprBase AsChecked(SExprBase value, ImplicitConversion.Outcome? tried) =>
        tried is ImplicitConversion.Made made ? made.Value : value;

    // In the order of Way.
    private static readonly KeywordValue[] WayNames = [new("exact"), new("derived"), new("converted")];

    private SExprBase FilterFunction(string parameter, SExprBase written, Environment env)
    {
        var made = Eval(written, env);
        if (made is not ClosureValue closure || !TakesArguments(closure, 2))
            throw Admission.Bad($"The filter of {parameter} has to be written with fn or defn and take a type and a way, got {Blame.ShownWithin(made, 60)}",
                written, "this is not a function of two arguments", "Write it as (fn [given way] ...).");
        RequirePureAt(closure, written, $"The filter of {parameter}", _ => true, "a filter cannot do this",
            "Take the call out. A filter decides from the type and the way alone.");
        return made;
    }

    private SExprBase ConverterFunction(string parameter, SExprBase written, Environment env)
    {
        var made = Eval(written, env);
        if (made is not ClosureValue closure || !TakesArguments(closure, 1))
            throw Admission.Bad($"The converter of {parameter} has to be written with fn or defn and take one argument, got {Blame.ShownWithin(made, 60)}",
                written, "this is not a function of one argument", "Write it as (fn [given] ...).");
        // What a .NET method does is not known, and parsing with one is what a converter is mostly for.
        RequirePureAt(closure, written, $"The converter of {parameter}", effect => effect != Effect.Unknown,
            "a converter cannot do this", "Take the call out. A converter only makes a value from the one it is given.");
        return made;
    }

    private static bool TakesArguments(ClosureValue closure, int count) =>
        closure.Required <= count && (closure.IsVariadic || closure.RestIndex >= count);

    private void RequirePureAt(ClosureValue closure, SExprBase written, string what, Func<Effect, bool> refuses,
        string label, string hint, string? title = null)
    {
        var walk = new EffectWalk(this, Declarations()) { SkipsUndefined = true };
        walk.Asked(closure, closure.Name ?? what);
        if (walk.Found.Causes.FirstOrDefault(c => refuses(c.Effect)) is { } cause)
            throw Admission.Bad($"{what} has to be pure, but calls {cause.Called}",
                cause.At.IsKnown ? new Symbol(cause.Called) { Position = cause.At } : written, label, hint, title);
    }

    private SExprBase Accepted(string parameter, Acceptance acceptance, TypeExpr wanted, SExprBase value, SourcePosition at)
    {
        if (acceptance.Function is { } function) return Called(function, [value], at, ConverterFailed, parameter);
        var choices = ImplicitConversion.Choices(wanted).ToList();
        // The program's own come first, so that a .NET cast to an earlier choice does not stand in for one.
        foreach (var choice in choices)
            if (_conversions.For(value, choice, explicitToo: true) is { } own) return Convert(own, value, at);
        foreach (var choice in choices)
            if (Conversions.KeyOf(choice) is Type target && DotNet.TryCast(value, target, out var made)) return DotNet.ToLispish(made);

        return value;
    }

    // What a filter or a converter gives, where its failing is said of the parameter.
    private SExprBase Called(SExprBase function, SExprBase[] args, SourcePosition at,
        Func<string, EvalException, SourcePosition, EvalException> failure, string parameter)
    {
        SExprBase result = NilValue.Instance;
        EvalException? failed = null;
        try
        {
            result = Invoke(function, args, at);
        }
        catch (EvalException e)
        {
            failed = e;
        }

        // Thrown outside the catch, so that the error is raised from this line.
        if (failed is not null) throw failure(parameter, failed, at);
        return result;
    }

    private static EvalException ConverterFailed(string parameter, EvalException thrown, SourcePosition at)
    {
        var message = $"The converter of {parameter} failed: {thrown.Message}";
        return new EvalException(message, at.IsKnown ? at : thrown.Position, thrown)
        {
            Explain = _ => new Diagnostic("Conversion failed")
            {
                Primary = new Label(default, "this argument was being converted"),
                Text = message,
                Hint = "Give a value that the converter accepts."
            }
        };
    }

    private static EvalException FilterFailed(string parameter, EvalException thrown, SourcePosition at)
    {
        var message = $"The filter of {parameter} failed: {thrown.Message}";
        return new EvalException(message, at.IsKnown ? at : thrown.Position, thrown)
        {
            Explain = _ => new Diagnostic("Filter failed")
            {
                Primary = new Label(default, "this argument was being filtered"),
                Text = message,
                Hint = $"Make the filter of {parameter} answer for every type and way."
            }
        };
    }

    // Why the filter of a parameter does not let a value in that arrives this way, or null where it does.
    private ImplicitConversion.Refused? Filtered(Admission admission, string parameter, SExprBase value, Way way, SourcePosition at)
    {
        if (!admission.Allows(way)) return new ImplicitConversion.Refused(way);
        if (admission.IsRejected(value)) return new ImplicitConversion.Refused(way) { ByType = true };
        if (admission.Function is not { } function) return null;
        var answer = Called(function, [TypeOf(value), WayNames[(int)way]], at, FilterFailed, parameter);
        return IsTruthy(answer) ? null : new ImplicitConversion.Refused(way) { ByType = true };
    }

    // Why the parameter does not let the value in, or null where it does. Nothing is converted.
    private ImplicitConversion.Refused? Refusal(Admission admission, string parameter, SExprBase value, TypeExpr type,
        bool fits, SourcePosition at)
    {
        Way way;
        // A keyword for an enum is converted, though the type takes it.
        if (fits)
        {
            var keyword = Converted(value, type) != value;
            if (!keyword && admission.TakesAllThatFit) return null;
            way = keyword ? Way.Converted : Admission.WayOf(value, type);
        }
        else if (ImplicitConversion.Exists(value, type, _conversions) || Converted(value, type) != value) way = Way.Converted;
        else return null;
        return Filtered(admission, parameter, value, way, at);
    }

    // Why a value that has a conversion could not be converted, or null where it has none.
    private static EvalException? Unconverted(string function, string subject, DeclaredParameter declared, SExprBase given,
        ImplicitConversion.Outcome? tried, SExprBase? written, SourcePosition at, int argument = -1)
    {
        var shown = Blame.ShownWithin(given, 60);
        var expected = Description(declared.Type) ?? declared.Written;
        var (title, what, hint) = tried switch
        {
            ImplicitConversion.Refused { ByType: true } =>
                ("Type refused", $"{shown} is {Blame.Describe(given)}, which {subject} does not take",
                    $"Give a value of another type, or change what {subject} lets in."),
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
