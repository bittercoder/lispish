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

    // A defconversion, which the evaluator runs.
    internal sealed record Own(UserConversion Conversion) : Outcome;

    internal static bool Exists(SExprBase value, TypeExpr wanted, Conversions conversions) =>
        value is not NilValue
        && (!conversions.IsEmpty && OwnFor(value, wanted, conversions).Any()
            || DotNet.Natural(value) is { } held && Targets(wanted).Any(t => Converts(held.GetType(), t.Type)));

    private static IEnumerable<(string Choice, object? Key, Outcome Outcome)> OwnFor(
        SExprBase value, TypeExpr wanted, Conversions conversions) =>
        from choice in Choices(wanted)
        let found = conversions.For(value, choice)
        where found is not null
        select (choice.ToString()!, Conversions.KeyOf(choice), (Outcome)new Own(found));

    // The declared type, or the choices of an (or ...).
    internal static IEnumerable<TypeExpr> Choices(TypeExpr wanted) => wanted switch
    {
        BoundedType bounded => Choices(bounded.Type),
        WhereType where => Choices(where.Type),
        UnionType union => union.Choices.SelectMany(Choices),
        _ => [wanted]
    };

    // Null where there is no conversion.
    internal static Outcome? Of(SExprBase value, TypeExpr wanted, Conversions conversions)
    {
        if (value is NilValue) return null;
        if (!conversions.IsEmpty && OwnFor(value, wanted, conversions).ToList() is { Count: > 0 } own)
        {
            // A conversion of the program's own counts as one choice beside those that .NET has.
            var others = Targets(wanted).DistinctBy(t => t.Type).Where(t => own.All(o => !t.Type.Equals(o.Key)))
                .Select(t => (t.Name, Outcome: To(value, t.Type))).Where(o => o.Outcome is not null).ToList();
            var all = own.DistinctBy(o => o.Choice).Select(o => (o.Choice, o.Outcome))
                .Concat(others.Select(o => (o.Name, o.Outcome!))).ToList();
            return all.Count == 1 ? all[0].Item2 : new Ambiguous([.. all.Select(a => a.Item1)]);
        }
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
    internal static TypeExpr Arriving(TypeExpr given, TypeExpr wanted, Conversions conversions)
    {
        if (given is UnionType union)
        {
            var choices = union.Choices.Select(c => Arriving(c, wanted, conversions)).ToList();
            return choices.SequenceEqual(union.Choices) ? given : TypeSubstitution.Union([.. choices]);
        }

        if (!conversions.IsEmpty && OwnArriving(given, wanted, conversions) is { } own) return own;

        // Conversion changes a value and so what is said of it, but not which class an object is of.
        if (given is BoundedType bounded && ClassConstraints.ModeOf(given) is null) given = bounded.Type;
        if (given is not NamedType { Arguments.Count: 0 } named || given.Equals(TypeExpr.Nil)
            || Relations.Fits(given, wanted) || Source(named.Name) is not { } source)
            return given;

        var found = Targets(wanted).Where(t => Converts(source, t.Type)).Select(t => t.Name).Distinct().ToList();
        return found is [var only] ? new NamedType(only) : given;
    }

    // The choice that a defconversion of the given type's values leads to, where there is exactly one.
    private static TypeExpr? OwnArriving(TypeExpr given, TypeExpr wanted, Conversions conversions)
    {
        if (Relations.Fits(given, wanted)) return null;
        var names = NamesOf(given).ToList();
        var found = Choices(wanted)
            .Where(to => names.Any(from => conversions.Declares(from, (NameOf(to), ModuleOf(to))))).Take(2).ToList();
        return found is [var only] ? only : null;
    }

    private static IEnumerable<(string Name, string? Module)> NamesOf(TypeExpr type)
    {
        yield return (NameOf(type), ModuleOf(type));
        if (type is DeclaredType { Declared: { } use }) yield return (use.Definition.Name, use.Definition.Module);
    }

    private static string? ModuleOf(TypeExpr type) => type switch
    {
        BoundedType bounded => ModuleOf(bounded.Type),
        DeclaredType { Declared: { } use } => use.Definition.Module,
        _ => null
    };

    internal static string NameOf(TypeExpr type) => type switch
    {
        BoundedType bounded => NameOf(bounded.Type),
        DeclaredType declared => Conversions.Bare(declared.Name),
        NamedType named => named.Name,
        _ => type.ToString()!
    };

    private static Type? Source(string name) => name == "Integer" ? typeof(long) : TypeRules.Find(name);

    private static bool Converts(Type source, Type target) =>
        Admit.TakesOnlyItsOwn(target)
        && (DotNet.WholeTypes.Contains(source) || source == typeof(float) && target == typeof(double))
        || DotNet.HasImplicit(source, target);
}
