namespace Lispish;

// How to put right a number that is given where a Double or a Single is declared, as neither takes another number.
public sealed partial class Evaluator
{
    private static (string Hint, IReadOnlyList<Fix> Fixes)? ConvertingToFloat(
        TypeExpr wanted, SExprBase given, SourcePosition at) =>
        given is IntValue or BigIntValue or ByteValue or RatioValue or DecimalValue or FloatValue or DoubleValue
            ? ConvertingToFloat(wanted, at)
            : null;

    private static (string Hint, IReadOnlyList<Fix> Fixes)? ConvertingToFloat(
        TypeExpr wanted, TypeExpr given, SourcePosition at) =>
        given is NamedType { Arguments.Count: 0 } number && Unify.IsNumber(number.Name) ? ConvertingToFloat(wanted, at) : null;

    private static (string Hint, IReadOnlyList<Fix> Fixes)? ConvertingToFloat(TypeExpr wanted, SourcePosition at)
    {
        var type = TypeSubstitution.WithoutNil(wanted);
        if (type is BoundedType bounded) type = bounded.Type;
        if (type is not NamedType { Arguments.Count: 0 } named) return null;
        var carrier = TypeRules.Find(named.Name);
        if (carrier != typeof(double) && carrier != typeof(float)) return null;

        var (name, convert) = carrier == typeof(double) ? ("Double", "double") : ("Single", "cast Single");
        if (!at.IsKnown || Hooks.ExpressionAt(at) is not { } written)
            return ($"Convert the number to a {name} first, as in ({convert} n).", []);
        var code = carrier == typeof(double) && written.All(c => char.IsAsciiDigit(c) || c == '-')
            ? $"{written}.0"
            : $"({convert} {written})";
        return Fix.Replace(at, code) is { } fix
            ? ($"Convert the number to a {name}:", [fix])
            : ($"Convert the number to a {name} first, as in ({convert} n).", []);
    }
}
