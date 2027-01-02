namespace Lispish;

internal static partial class DotNet
{
    // Whether .NET has an op_Implicit of either type that takes a value of the one and gives the other.
    internal static bool HasImplicit(Type source, Type target) =>
        target != typeof(object) && !target.IsInterface && !target.IsAssignableFrom(source)
        && ImplicitOperators(source, target).Any(o => o.Taken.IsAssignableFrom(source)
            || Widenings.TryGetValue(source, out var wider) && wider.Contains(o.Taken)
            // An Integer that is in the range of a smaller type is passed as that type.
            || source == typeof(long) && Integrals.Any(i => i.Type == o.Taken));

    // Whether there is an operator, implicit or explicit, that makes the one type into the other.
    internal static bool HasOperator(Type source, Type target) =>
        HasImplicit(source, target)
        || source.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Concat(target.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            .Any(m => m.Name == "op_Explicit" && m.ReturnType == target && m.GetParameters() is [{ } taken]
                      && taken.ParameterType.IsAssignableFrom(source));

    // False where there is no operator for the value. thrown is what an operator threw, where one did.
    internal static bool TryOperator(SExprBase value, Type target, out SExprBase converted, out Exception? thrown)
    {
        (converted, thrown) = (value, null);
        // A record, a collection or a function is passed as it is or not at all.
        if (value is not (DotNetObject or TypedValue or StringValue or IntValue or ByteValue or BigIntValue or FloatValue
                or DoubleValue or DecimalValue or BooleanValue or CharacterValue)
            || Natural(value) is not { } held
            || !TryImplicit(held, held.GetType(), target, out var made, out thrown))
            return false;
        converted = ToLispish(made.Value);
        return true;
    }
}
