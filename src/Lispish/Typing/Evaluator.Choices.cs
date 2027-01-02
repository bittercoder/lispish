namespace Lispish;

// What is said of a value that is none of those a type lists, which is a closed set or an enum.
public sealed partial class Evaluator
{
    // An enum from .NET can have hundreds of members, which would bury what is said.
    private const int MaxListed = 20;

    internal static IReadOnlyList<TypeValue>? ChoicesOf(TypeExpr type) => type switch
    {
        _ when TypeSubstitution.WithoutNil(type) is ValuesType { Open: false } values => values.Values,
        _ => EnumOf(type) is { } found ? DotNet.EnumValues(found) : null
    };

    internal static bool TakesEnum(TypeExpr type) =>
        TypeSubstitution.WithoutNil(type) is ValuesType { IsEnum: true } || EnumOf(type) is not null;

    // The values of the enum or set that a name stands for in the session, if it stands for one.
    internal IReadOnlyList<TypeValue>? ChoicesNamed(string name)
    {
        try
        {
            return ValuesOf(new Symbol(name), _replScope ?? _global);
        }
        catch (EvalException)
        {
            return null;
        }
    }

    private static EvalException WrongChoice(string function, DeclaredParameter declared, IReadOnlyList<TypeValue> choices,
        SExprBase given, SourcePosition written, SourcePosition at) =>
        WrongChoice(function, declared.Name, choices, given, written.IsKnown ? written : at, declared.At, written.IsKnown);

    /// <summary>A value that a parameter does not take, which is one of those listed.</summary>
    internal static EvalException WrongChoice(string function, string parameter, IReadOnlyList<TypeValue> choices,
        SExprBase given, SourcePosition at, SourcePosition declaredAt = default, bool atArgument = false)
    {
        var values = choices.Select(c => c.Value.ToSyntax()).ToList();
        var shown = Blame.ShownWithin(given, 60);
        return new EvalException($"{function}: {parameter} must be one of {Suggest.Join(values, "or")}, but was given {shown}", at)
        {
            Explain = _ =>
            {
                var near = given is KeywordValue ? Suggest.Similar(shown, values).ToList() : [];
                // A member of an enum may be near only once case and hyphens are set aside.
                if (given is KeywordValue && near.Count == 0) near = [.. Suggest.SimilarMembers(shown, values)];
                return new Diagnostic("Unknown value")
                {
                    Headline = $"`{parameter}` cannot be `{shown}`",
                    Primary = new Label(default, atArgument ? $"{parameter} cannot be {shown}" : $"{function} is given {shown}"),
                    Secondary = declaredAt.IsKnown ? [new Label(declaredAt, $"{parameter} is declared here")] : [],
                    ExpectedIntro = $"{function}: {parameter} is one of",
                    Expected = Listed(choices),
                    Hint = Suggest.DidYouMean(near) ?? "Use one of those.",
                    Fixes = atArgument ? FixEdits.Renames(at, shown, near) : []
                };
            }
        };
    }

    // What WrongChoice says, for a built-in function, which learns where the value was written only once the error is
    // out of it. A check before running judges the same set, so both say this.
    private static EvalException UnknownChoice(string function, string parameter, ValuesType set, SExprBase given, Spot at)
    {
        var values = set.Written();
        var shown = Blame.ShownWithin(given, 60);
        var near = given is KeywordValue ? Suggest.Similar(shown, values).ToList() : [];
        const string title = "Unknown value";
        return EvalException.About($"{function}: {parameter} must be one of {set.Spelled()}, but was given {shown}",
            new CallFault(at, title, $"{parameter} cannot be {shown}")
            {
                Whole = new Diagnostic(title) { Headline = $"`{parameter}` cannot be `{shown}`", ExpectedIntro = $"{function}: {parameter} is one of", Expected = Listed(set.Values) },
                Hint = Suggest.DidYouMean(near) ?? "Use one of those.",
                Rename = (shown, near)
            });
    }

    // Each value on a line of its own, with what is said of it in a column beside.
    private static string Listed(IReadOnlyList<TypeValue> all)
    {
        var choices = all.Take(MaxListed).ToList();
        var values = choices.Select(c => c.Value.ToSyntax()).ToList();
        var width = values.Max(v => v.Length);
        var lines = choices.Select((c, i) => c.Description is null ? values[i] : $"{values[i].PadRight(width)}  {c.Description}");
        return string.Join('\n', all.Count > MaxListed ? lines.Append($"and {all.Count - MaxListed} more") : lines);
    }

    // Whether an enum's value is the one that keywords name, which is what =, case and match ask. A keyword that names
    // no member can only be a mistake.
    // With a place in the call, the error is shown there, as the keyword may have been written elsewhere.
    private static bool IsWrittenAs(Enum value, SExprBase written, string form, Spot? compared = null)
    {
        var type = value.GetType();
        if (DotNet.TryConvert(written, type, out var converted)) return value.Equals(converted.Value);

        var values = DotNet.EnumValues(type).Select(v => v.Value.ToSyntax()).ToList();
        var unknown = written is SetValue set
            ? set.Items.FirstOrDefault(i => i is not KeywordValue k || DotNet.EnumMember(k.Name, type) is null) ?? written
            : written;
        var message = $"{form}: {DotNet.NameOf(type)} is one of {Suggest.Join(values, "or")}, not {unknown.ToSyntax()}";
        var near = () => Suggest.SimilarMembers(unknown.ToSyntax(), values).ToList();
        var title = $"Unknown {DotNet.NameOf(type)}";
        var label = $"{unknown.ToSyntax()} is not a {DotNet.NameOf(type)}";
        if (compared is { } at)
            throw EvalException.About(message, new CallFault(at, title, label)
            {
                Hint = Suggest.DidYouMean(near()) ?? "Use one of its values.",
                Rename = (unknown.ToSyntax(), near())
            });

        // At the keyword where it was written, so that the call is not underlined.
        throw new EvalException(message, unknown.Position)
        {
            Explain = _ =>
            {
                var meant = near();
                return new Diagnostic(title)
                {
                    Primary = new Label(default, label),
                    Hint = Suggest.DidYouMean(meant) ?? "Use one of its values.",
                    Fixes = unknown.Position.IsKnown ? FixEdits.Renames(unknown.Position, unknown.ToSyntax(), meant) : []
                };
            }
        };
    }

    /// <summary>What comparing a value of an enum with a keyword or set that stands for none of its values throws.</summary>
    internal static EvalException? UnknownToEnum(Type type, SExprBase written, string form)
    {
        try
        {
            IsWrittenAs((Enum)Enum.ToObject(type, 0), written, form);
            return null;
        }
        catch (EvalException unknown)
        {
            return unknown;
        }
    }

    // True if a value is the constant that a case or a match clause names.
    private static bool Matches(SExprBase value, SExprBase constant, string form) => value is DotNetObject { Value: Enum held }
        && constant is KeywordValue or SetValue
            ? IsWrittenAs(held, constant, form)
            : Sequences.AreEqual(value, constant);
}
