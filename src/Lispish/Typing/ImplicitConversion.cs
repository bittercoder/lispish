using System.Numerics;

namespace Lispish;

// What is passed to a parameter, stored in a field or returned where its declared type does not take it as it is, and
// C# or .NET would convert it. The value is converted first and then checked, constraints included.
internal static class ImplicitConversion
{
    internal abstract record Outcome;

    internal sealed record Made(SExprBase Value) : Outcome;

    // The number that the type has no exact value for.
    internal sealed record Inexact(Type To) : Outcome;

    // More than one choice of an (or ...) has a conversion.
    internal sealed record Ambiguous(IReadOnlyList<string> Choices) : Outcome;

    internal sealed record Failed(Type To, Exception Thrown) : Outcome;

    // The filter of the parameter does not let in an argument that arrives this way.
    internal sealed record Refused(Way Way) : Outcome
    {
        // By what it is the type of, and not by the way alone.
        public bool ByType { get; init; }
    }

    internal static bool Exists(SExprBase value, TypeExpr wanted) =>
        value is not NilValue && DotNet.Natural(value) is { } held
        && Targets(wanted).Any(t => Converts(held.GetType(), t.Type));

    // Null where there is no conversion.
    internal static Outcome? Of(SExprBase value, TypeExpr wanted)
    {
        if (value is NilValue) return null;
        // Most parameters name one type, which needs nothing gathered.
        if (wanted is NamedType) return Targets(wanted).FirstOrDefault() is { Type: { } only } ? To(value, only) : null;
        var found = new System.Collections.Generic.List<(string Choice, Outcome Outcome)>();
        // Two choices of one type, which their constraints tell apart, are converted to once.
        foreach (var (choice, type) in Targets(wanted).DistinctBy(t => t.Type))
            if (To(value, type) is { } outcome)
                found.Add((choice, outcome));
        return found.Count switch
        {
            0 => null,
            1 => found[0].Outcome,
            _ => new Ambiguous([.. found.Select(f => f.Choice)])
        };
    }

    // The .NET types that a value may be converted to: the declared one, or those of the choices of an (or ...).
    private static IEnumerable<(string Name, Type Type)> Targets(TypeExpr wanted) => wanted switch
    {
        BoundedType bounded => Targets(bounded.Type),
        WhereType where => Targets(where.Type),
        UnionType union => union.Choices.SelectMany(Targets),
        NamedType { Arguments.Count: 0 } named when TypeRules.Find(named.Name) is { } found =>
            [(named.Name, System.Nullable.GetUnderlyingType(found) ?? found)],
        _ => []
    };

    private static Outcome? To(SExprBase value, Type target)
    {
        if (Admit.TakesOnlyItsOwn(target))
        {
            if (Whole(value) is { } whole) return Number(whole, target);
            if (value is FloatValue single && target == typeof(double)) return new Made(new DoubleValue(single.Value));
        }

        return DotNet.TryOperator(value, target, out var converted, out var thrown) ? new Made(converted)
            : thrown is null ? null
            : new Failed(target, thrown);
    }

    private static BigInteger? Whole(SExprBase value) => value switch
    {
        ByteValue b => b.Value,
        IntValue i => i.Value,
        BigIntValue b => b.Value,
        TypedValue { Value: sbyte or byte or short or ushort or int or uint or long or ulong or BigInteger } t =>
            Whole(DotNet.ToLispish(t.Value)),
        _ => null
    };

    // C# rounds a long that a double cannot hold; here that is refused.
    private static Outcome Number(BigInteger whole, Type target)
    {
        if (target == typeof(decimal))
            return whole >= (BigInteger)decimal.MinValue && whole <= (BigInteger)decimal.MaxValue
                ? new Made(new DecimalValue((decimal)whole))
                : new Inexact(target);
        var nearest = target == typeof(float) ? (float)(double)whole : (double)whole;
        if (!double.IsFinite(nearest) || new BigInteger(nearest) != whole) return new Inexact(target);
        return new Made(target == typeof(float) ? new FloatValue((float)nearest) : new DoubleValue(nearest));
    }

    // The type that a value of a known type arrives as, so that the checker reports nothing where a conversion exists.
    // The same type where none does.
    internal static TypeExpr Arriving(TypeExpr given, TypeExpr wanted)
    {
        if (given is UnionType union)
        {
            var choices = union.Choices.Select(c => Arriving(c, wanted)).ToList();
            return choices.SequenceEqual(union.Choices) ? given : TypeSubstitution.Union([.. choices]);
        }

        // Conversion changes a value and so what is said of it, but not which class an object is of.
        if (given is BoundedType bounded && ClassConstraints.ModeOf(given) is null) given = bounded.Type;
        if (given is not NamedType { Arguments.Count: 0 } named || given.Equals(TypeExpr.Nil)
            || Relations.Fits(given, wanted) || Source(named.Name) is not { } source)
            return given;

        var found = Targets(wanted).Where(t => Converts(source, t.Type)).Select(t => t.Name).Distinct().ToList();
        return found is [var only] ? new NamedType(only) : given;
    }

    private static Type? Source(string name) => name == "Integer" ? typeof(long) : TypeRules.Find(name);

    private static bool Converts(Type source, Type target) =>
        Admit.TakesOnlyItsOwn(target)
        && (DotNet.WholeTypes.Contains(source) || source == typeof(float) && target == typeof(double))
        || DotNet.HasImplicit(source, target);
}
