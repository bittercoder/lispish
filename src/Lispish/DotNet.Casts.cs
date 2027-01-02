using System.Numerics;
using System.Reflection;

namespace Lispish;

/// <summary>
/// A value written as <c>(cast Type value)</c> or <c>(as Type value)</c> where a .NET member takes it. As in C#, that
/// type, and not what the value happens to be, decides which overload is called.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record TypedValue(object? Value, Type Type) : AtomBase
{
    internal override string KindName => Blame.TypeName(Type);

    internal override bool TryWriteJson(System.Text.Json.Utf8JsonWriter writer, System.Text.Json.JsonSerializerOptions options)
    {
        if (Value is null) writer.WriteNullValue();
        else System.Text.Json.JsonSerializer.Serialize(writer, Value, Type, options);
        return true;
    }

    public override string ToSyntax() =>
        $"(cast {DotNet.NameOf(Type)} {(Value is null ? "nil" : DotNet.ToLispish(Value).ToSyntax())})";
}

internal static partial class DotNet
{
    // C#'s implicit numeric conversions, closest first.
    private static readonly Dictionary<Type, Type[]> Widenings = new()
    {
        [typeof(sbyte)] = [typeof(short), typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal)],
        [typeof(byte)] = [typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
            typeof(float), typeof(double), typeof(decimal)],
        [typeof(short)] = [typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal)],
        [typeof(ushort)] = [typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double),
            typeof(decimal)],
        [typeof(int)] = [typeof(long), typeof(float), typeof(double), typeof(decimal)],
        [typeof(uint)] = [typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal)],
        [typeof(long)] = [typeof(float), typeof(double), typeof(decimal)],
        [typeof(ulong)] = [typeof(float), typeof(double), typeof(decimal)],
        [typeof(char)] = [typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float),
            typeof(double), typeof(decimal)],
        [typeof(float)] = [typeof(double)]
    };

    // A value with a type given to it goes only where C# would let a value of that type go.
    private static bool TryConvertTyped(TypedValue typed, Type target, out Converted converted)
    {
        converted = default;
        if (typed.Type == target) converted = new(typed.Value, 0);
        else if (target.IsAssignableFrom(typed.Type)) converted = new(typed.Value, target == typeof(object) ? 30 : 20);
        else if (Widenings.TryGetValue(typed.Type, out var wider) && Array.IndexOf(wider, target) is >= 0 and var at
                 && typed.Value is not null)
        {
            var value = typed.Value is char c ? (int)c : typed.Value;
            converted = new(System.Convert.ChangeType(value, target), 1 + at);
        }
        else return typed.Value is not null && TryImplicit(typed.Value, typed.Type, target, out converted, constant: false);

        return true;
    }

    /// <summary>Whether .NET turns what code gives, which is a whole number or a Single, into the number type wanted.</summary>
    internal static bool WidensNumber(SExprBase code, TypeExpr? known, Type target)
    {
        var wanted = Nullable.GetUnderlyingType(target) ?? target;
        if (!Admit.TakesOnlyItsOwn(wanted) || TypeSyntax.IsLiteral(code) && !TryConvert(code, wanted, out _)) return false;
        bool Gives(string type) => known is null
            ? TypeSyntax.IsLiteral(code) && Admit.Accepts(code, new NamedType(type))
            : Relations.Fits(known, new NamedType(type));
        return Gives("Integer") || wanted == typeof(double) && Gives("Single");
    }

    /// <summary>
    /// What a cast of the value to the type gives, converting it as C# would: numbers are truncated, enums and
    /// characters convert to and from numbers, and a type's own conversion operators are used.
    /// </summary>
    public static bool TryCast(SExprBase value, Type target, out object? result)
    {
        result = null;
        var natural = Natural(value);
        var wanted = Nullable.GetUnderlyingType(target) ?? target;

        if (natural is null) return !target.IsValueType || wanted != target;
        if (wanted.IsInstanceOfType(natural))
        {
            result = natural;
            return true;
        }

        try
        {
            if (TryCastNumber(value, natural, wanted, out result)) return true;
            if (TryConvert(value, target, out var converted))
            {
                result = converted.Value;
                return true;
            }

            // A cast asks for the copy that passing a list to a mutable collection does not make.
            if (IsList(value) && MutableFor(wanted) is { } made && CollectionFor(made) is { } collection
                && TryConvertToCollection(value, collection, out converted))
            {
                result = converted.Value;
                return true;
            }

            return TryConversionOperator(natural, wanted, out result);
        }
        catch (OverflowException)
        {
            return false;
        }
        catch (EvalException) // such as an infinity to an integer
        {
            return false;
        }
    }

    /// <summary>
    /// What <c>as</c> gives: the value as the type, if it can be passed there without being changed, as an argument
    /// of a method could. Unlike a cast, it never truncates a number or uses an explicit conversion.
    /// </summary>
    public static bool TryAs(SExprBase value, Type target, out object? result)
    {
        var fits = TryConvert(value, target, out var converted);
        result = fits ? converted.Value : null;
        return fits;
    }

    private static bool TryCastNumber(SExprBase value, object natural, Type target, out object? result)
    {
        result = null;
        var isNumber = value is ByteValue or IntValue or BigIntValue or DecimalValue or RatioValue or FloatValue
            or DoubleValue;
        if (!isNumber && natural is not (char or Enum)) return false;

        var number = natural switch
        {
            char c => Numbers.Int(c),
            Enum e => Numbers.Integer(Type.GetTypeCode(e.GetType()) == TypeCode.UInt64
                ? System.Convert.ToUInt64(e)
                : System.Convert.ToInt64(e)),
            _ => value
        };

        if (target == typeof(double)) result = Evaluator.ToDouble(number);
        else if (target == typeof(float)) result = Evaluator.ToFloat(number);
        else if (target == typeof(decimal)) result = Evaluator.ToDecimal(number);
        else if (target == typeof(BigInteger)) result = Evaluator.Truncate(number);
        else if (target == typeof(char)) result = checked((char)Evaluator.Truncate(number));
        else if (target.IsEnum)
        {
            var underlying = System.Convert.ChangeType((long)Evaluator.Truncate(number), target.GetEnumUnderlyingType());
            result = Enum.ToObject(target, underlying);
        }
        else if (Integrals.Any(i => i.Type == target))
        {
            var integer = Evaluator.Truncate(number);
            var (_, min, max) = Integrals.First(i => i.Type == target);
            if (integer < min || integer > max) throw new OverflowException();
            result = target == typeof(ulong)
                ? (ulong)integer
                : System.Convert.ChangeType((long)integer, target);
        }
        else return false;

        return true;
    }

    // The implicit or explicit operator of either type that cast would run for a value of the source type.
    private static MethodInfo? ConversionOperator(Type source, Type target) =>
        new[] { source, target }
            .SelectMany(ConversionsOf)
            .FirstOrDefault(m => target.IsAssignableFrom(m.ReturnType)
                && ProfileOf(m).Parameters is [var from] && from.ParameterType.IsAssignableFrom(source));

    private static bool TryConversionOperator(object value, Type target, out object? result)
    {
        var conversion = ConversionOperator(value.GetType(), target);
        result = conversion is null ? null : Guard("cast", () => conversion.Invoke(null, [value]));
        return conversion is not null;
    }

    // The type whose members .Member uses, which a cast can narrow, such as to an interface implemented explicitly.
    private static Type MemberType(SExprBase receiver, object value) =>
        receiver is TypedValue typed && typed.Type != typeof(object) ? typed.Type : value.GetType();

    // The methods that .Name may call on a value of a type.
    internal static IEnumerable<MethodInfo> InstanceMethods(Type type, string name) =>
        InstanceMembersOf(type, name).OfType<MethodInfo>();

    // Whether a type derives from or implements another, which may be a generic definition.
    internal static bool Implements(Type type, Type target) =>
        type != target && (target.IsGenericTypeDefinition ? TypeRules.Is(type, target) : target.IsAssignableFrom(type));

    // Whether there is a public field or property that a Lispish name writes.
    internal static bool HasValueMember(Type type, string name) =>
        InstanceMembersOf(type, MemberName(name)).Any(m => m is FieldInfo or PropertyInfo);

    // The public instance members of a name, which for an interface include those of the interfaces it extends.
    private static MemberInfo[] InstanceMembersOf(Type type, string name) => ProfileOf(type).Instance(name);
}
