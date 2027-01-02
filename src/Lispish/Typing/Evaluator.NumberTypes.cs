namespace Lispish;

// How to put right a number that is given where a Double, a Single or a Decimal is declared, as none takes another number.
public sealed partial class Evaluator
{
    private static (string Hint, IReadOnlyList<Fix> Fixes)? ConvertingNumber(
        TypeExpr wanted, SExprBase given, SourcePosition at) =>
        given is IntValue or BigIntValue or ByteValue or RatioValue or DecimalValue or FloatValue or DoubleValue
            ? ConvertingNumber(wanted, at)
            : null;

    private static (string Hint, IReadOnlyList<Fix> Fixes)? ConvertingNumber(
        TypeExpr wanted, TypeExpr given, SourcePosition at) =>
        given is NamedType { Arguments.Count: 0 } number && Unify.IsNumber(number.Name) ? ConvertingNumber(wanted, at) : null;

    private static (string Hint, IReadOnlyList<Fix> Fixes)? ConvertingNumber(TypeExpr wanted, SourcePosition at)
    {
        var type = TypeSubstitution.WithoutNil(wanted);
        if (type is BoundedType bounded) type = bounded.Type;
        if (type is not NamedType { Arguments.Count: 0 } named) return null;
        var carrier = TypeRules.Find(named.Name);
        if (carrier is null || !Admit.TakesOnlyItsOwn(carrier)) return null;

        var (name, convert, ending) = carrier == typeof(double) ? ("Double", "double", ".0")
            : carrier == typeof(decimal) ? ("Decimal", "decimal", "M")
            : ("Single", "cast Single", null);
        if (!at.IsKnown || Hooks.ExpressionAt(at) is not { } written)
            return ($"Convert the number to a {name} first, as in ({convert} n).", []);
        var code = ending is not null && written.All(c => char.IsAsciiDigit(c) || c == '-')
            ? written + ending
            : $"({convert} {written})";
        return Fix.Replace(at, code) is { } fix
            ? ($"Convert the number to a {name}:", [fix])
            : ($"Convert the number to a {name} first, as in ({convert} n).", []);
    }
}
