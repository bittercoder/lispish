using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Lispish;

/// <summary>
/// Put on a property of a record's class whose .NET type does not say what it holds, such as <c>object</c> or a Lispish
/// list, so that System.Text.Json reads it back by the type the field was declared with. Not for use in your own code.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Property)]
public sealed class RecordFieldJsonAttribute(Type record, int field) : JsonConverterAttribute
{
    /// <inheritdoc/>
    public override JsonConverter CreateConverter(Type typeToConvert) => DotNet.FieldConverter(record, field, typeToConvert);
}

internal static partial class DotNet
{
    // What STJ cannot read back, or writes wrongly, without the field's declared type.
    private static bool NeedsFieldConverter(Type carrier)
    {
        var type = Nullable.GetUnderlyingType(carrier) ?? carrier;
        return type == typeof(object) || type == typeof(BigInteger) || type == typeof(Array)
            || type == typeof(System.Collections.IEnumerable) || typeof(SExprBase).IsAssignableFrom(type);
    }

    // System.Text.Json keeps what it has learnt of a type, which holds a collectible one in memory. This is how .NET's
    // own hot reload has it forget, and there is no public way.
    internal static void ForgetJsonTypes() => typeof(JsonSerializerOptions).Assembly
        .GetType("System.Text.Json.JsonSerializerOptionsUpdateHandler")?.GetMethod("ClearCache")
        ?.Invoke(null, [null]);

    // The .NET object of a union's case is written without saying which it is, and some records have no object at all,
    // so what is or holds one of those is serialized as Lispish's own value. Not where the caller says what to write it as.
    private static IReadOnlyList<SExprBase> AsLispishWrites(IReadOnlyList<SExprBase> args) =>
        args.Any(a => a is DotNetObject { Value: Type or JsonTypeInfo or JsonSerializerContext })
        || !args.Any(NeedsLispishWriter)
            ? args
            : [.. args.Select(a => NeedsLispishWriter(a) ? new DotNetObject(a) : a)];

    private static bool NeedsLispishWriter(SExprBase value) =>
        RuntimeHelpers.TryEnsureSufficientExecutionStack() && value switch
        {
            RecordValue record => record.IsCase || record.WritesByHand(),
            MapValue map => map.Items.Values.Any(NeedsLispishWriter),
            SetValue set => set.Items.Any(NeedsLispishWriter),
            List or VectorValue => Sequences.Items(value).Any(NeedsLispishWriter),
            _ => false
        };

    // A case of a union is written as the union, which says which case it is.
    internal static Type WrittenAs(object value)
    {
        var type = value.GetType();
        return RecordClasses.TryGetValue(type, out var record) && record.Union?.Base is { } shared && type.BaseType == shared
            ? shared
            : type;
    }

    internal static JsonConverter FieldConverter(Type record, int field, Type property)
    {
        // Only a record's class has the attribute, and it is registered before anything can ask for this.
        RecordClasses.TryGetValue(record, out var owner);
        return (JsonConverter)Activator.CreateInstance(typeof(FieldJson<>).MakeGenericType(property), owner!, field)!;
    }

    private sealed class FieldJson<T>(RecordType owner, int field) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            SExprBase value;
            var start = reader;
            try
            {
                value = ReadAs(ref reader, owner.Types[field]?.Type, owner, options);
            }
            // JSON that is not well formed is left to System.Text.Json, which says where.
            catch (JsonException) when (IsWellFormed(start))
            {
                // A value with no parts is the one that is wrong; otherwise it is something inside it.
                return Refuse(start.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject
                    ? null
                    : ReadUntyped(ref start, owner, options));
            }

            // A property of type object is given .NET's own value, where there is one.
            if (typeof(T) != typeof(object) && value is T lisp) return lisp;
            return Natural(value) switch
            {
                T natural => natural,
                null => default!,
                long n when typeof(T) == typeof(BigInteger) || typeof(T) == typeof(BigInteger?) => (T)(object)new BigInteger(n),
                _ => Refuse(value)
            };
        }

        private static bool IsWellFormed(Utf8JsonReader from)
        {
            try
            {
                // A value that is not all here yet is left unread, and has nothing wrong with it so far.
                from.TrySkip();
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private T Refuse(SExprBase? value)
        {
            var (name, type) = (owner.Fields[field], owner.Types[field]?.Type ?? TypeExpr.Any);
            throw RecordFaults.Of(
                $"{owner.Name}: {name} is {type}, and the JSON " + (value is null ? "holds something else" : $"gives {value.ToSyntax()}"), default,
                value is null ? $"an item in the JSON for {name} is of another type" : $"the JSON for {name} is {Blame.Describe(value)}",
                $"Give {MemberName(name)} JSON that reads as {type}, or change the type of {name}.");
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            if (value is BigInteger big) writer.WriteRawValue(big.ToString(CultureInfo.InvariantCulture));
            else if (value is null) writer.WriteNullValue();
            else JsonSerializer.Serialize(writer, value, WrittenAs(value), options);
        }
    }

    private static SExprBase ReadAs(
        ref Utf8JsonReader reader, TypeExpr? type, RecordType owner, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return NilValue.Instance;
        type = Unwrapped(type);
        switch (type)
        {
            case ValuesType values when values.Values.All(v => v.Value is KeywordValue or NilValue)
                                        && reader.TokenType == JsonTokenType.String:
                return new KeywordValue(reader.GetString()!.TrimStart(':'));
            case RunRecord { Record: var record }:
                return ReadObject(ref reader, record.ClrType(), options);
            case DeclaredType declared when owner.UnionClass(declared.Name) is { } shared:
                return ReadObject(ref reader, shared, options);
            case TupleType tuple when reader.TokenType == JsonTokenType.StartArray:
                return VectorValue.Of(ReadItems(ref reader, i => tuple.Items.ElementAtOrDefault(i), owner, options));
            case ShapeType shape when reader.TokenType == JsonTokenType.StartObject:
                return ReadMap(ref reader, key => new KeywordValue(key),
                    key => shape.Entries.FirstOrDefault(e => e.Key == key)?.Type, owner, options);
            case NamedType named:
                return ReadNamed(ref reader, named, owner, options);
            case UnionType union when reader.TokenType == JsonTokenType.Number:
                var exact = reader.TryGetDecimal(out var money) ? new DecimalValue(money) : null;
                var number = ReadNumber(ref reader);
                // JSON writes 2.0 and 2M as 2.
                SExprBase?[] readings = [number, new DoubleValue(Evaluator.ToDouble(number)), exact];
                return readings.FirstOrDefault(v => v is not null && Admit.Accepts(v, union)) ?? number;
            default:
                return ReadUntyped(ref reader, owner, options);
        }
    }

    private static SExprBase ReadNamed(
        ref Utf8JsonReader reader, NamedType named, RecordType owner, JsonSerializerOptions options)
    {
        var first = named.Arguments.Count > 0 ? named.Arguments[0] : null;
        var token = reader.TokenType;
        switch (named.Name)
        {
            case "List" or "Seq" or "Vector" or "Set" or "LazySeq" or "Array" when token == JsonTokenType.StartArray:
                return Collection(named, ReadItems(ref reader, _ => first, owner, options));
            case "Map" when token == JsonTokenType.StartObject:
                var (keys, values) = named.Arguments.Count == 2 ? (first, named.Arguments[1]) : (null, null);
                return ReadMap(ref reader, key => ReadKey(key, keys, owner, options), _ => values, owner, options);
            case "Keyword" when token == JsonTokenType.String:
                return new KeywordValue(reader.GetString()!);
            case "Symbol" when token == JsonTokenType.String:
                return new Symbol(reader.GetString()!);
            // Larger than a long can be written for an Integer, so it can be read.
            case "BigInteger" or "Integer" when token == JsonTokenType.Number:
                return ReadNumber(ref reader);
            case "Ratio" when token == JsonTokenType.String && reader.GetString()!.Split('/') is [var top, var bottom]
                              && BigInteger.TryParse(top, CultureInfo.InvariantCulture, out var numerator)
                              && BigInteger.TryParse(bottom, CultureInfo.InvariantCulture, out var denominator)
                              && !denominator.IsZero:
                return Numbers.Ratio(numerator, denominator);
            default:
                var carrier = BuiltInType.All.TryGetValue(named.Name, out var built) ? built.Carrier
                    : TryFindType(named.Name, out var found) ? found : null;
                // A keyword that was written for an enum stays one, and the enum's own value is a number.
                if (carrier is { IsEnum: true } && token == JsonTokenType.String)
                    return new KeywordValue(reader.GetString()!);
                return carrier is null || carrier == typeof(object) || typeof(SExprBase).IsAssignableFrom(carrier)
                    || carrier.IsInterface || carrier.IsAbstract
                    ? ReadUntyped(ref reader, owner, options)
                    : ReadObject(ref reader, carrier, options);
        }
    }

    private static SExprBase ReadObject(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        ToLispish(JsonSerializer.Deserialize(ref reader, type, options));

    // With no type to go by, JSON's own kinds: an array is a vector and an object is a map with string keys.
    private static SExprBase ReadUntyped(ref Utf8JsonReader reader, RecordType owner, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.True: return BooleanValue.True;
            case JsonTokenType.False: return BooleanValue.False;
            case JsonTokenType.String: return new StringValue(reader.GetString()!);
            case JsonTokenType.StartArray: return VectorValue.Of(ReadItems(ref reader, _ => null, owner, options));
            case JsonTokenType.StartObject:
                return ReadMap(ref reader, key => new StringValue(key), _ => null, owner, options);
            default: return ReadNumber(ref reader);
        }
    }

    private static SExprBase ReadNumber(ref Utf8JsonReader reader)
    {
        if (reader.TryGetInt64(out var whole)) return Numbers.Int(whole);
        using var number = JsonDocument.ParseValue(ref reader);
        return JsonData.Number(number.RootElement);
    }

    private static SExprBase Collection(NamedType named, SExprBase[] items)
    {
        switch (named.Name)
        {
            case "Vector": return VectorValue.Of(items);
            case "Set": return new SetValue([.. items]);
            case "LazySeq":
                var made = new List(items);
                return new LazySeq(() => made);
            case "Array":
                // Items that do not fit are left as a list, which the field then refuses.
                var element = named.Arguments.Count > 0 ? TypeRules.Carry(named.Arguments[0]).Carrier : typeof(object);
                return TryConvert(new List(items), element.MakeArrayType(), out var array)
                    ? new DotNetObject(array.Value!)
                    : new List(items);
            default: return new List(items);
        }
    }

    private static SExprBase[] ReadItems(
        ref Utf8JsonReader reader, Func<int, TypeExpr?> type, RecordType owner, JsonSerializerOptions options)
    {
        var items = new System.Collections.Generic.List<SExprBase>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            items.Add(ReadAs(ref reader, type(items.Count), owner, options));
        return [.. items];
    }

    private static MapValue ReadMap(
        ref Utf8JsonReader reader, Func<string, SExprBase> key, Func<string, TypeExpr?> type, RecordType owner,
        JsonSerializerOptions options)
    {
        var entries = System.Collections.Immutable.ImmutableDictionary.CreateBuilder<SExprBase, SExprBase>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString()!;
            reader.Read();
            entries[key(name)] = ReadAs(ref reader, type(name), owner, options);
        }

        return new MapValue(entries.ToImmutable());
    }

    private static TypeExpr? Unwrapped(TypeExpr? type) => type switch
    {
        BoundedType bounded => Unwrapped(bounded.Type),
        WhereType where => Unwrapped(where.Type),
        UnionType union when TypeSubstitution.WithoutNil(union) is var one && one != (TypeExpr)union => Unwrapped(one),
        _ => type
    };

    private static bool IsNumeric(Type type) =>
        type == typeof(BigInteger) || Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal;

    // A key is written as its text, which for a number is the number.
    private static SExprBase ReadKey(string key, TypeExpr? type, RecordType owner, JsonSerializerOptions options)
    {
        // An enum's own value is written as a key as it prints, such as :red, and a keyword as its name.
        if (key.StartsWith(':') && type is NamedType named && TryFindType(named.Name, out var found) && found.IsEnum)
            return TryConvert(new KeywordValue(key[1..]), found, out var member)
                ? ToLispish(member.Value)
                : new KeywordValue(key[1..]);
        var target = Unwrapped(type);
        // Only numbers and booleans are written in a key as they are in JSON; anything else is a string.
        var raw = target is NamedType plain && BuiltInType.All.TryGetValue(plain.Name, out var built)
            && built.Carrier is { } carrier && (carrier == typeof(bool) || IsNumeric(carrier));
        if (target is null or NamedType { Name: "String" or "Any" }) return new StringValue(key);
        var json = raw ? key : JsonSerializer.Serialize(key);
        var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(json));
        reader.Read();
        var read = ReadAs(ref reader, target, owner, options);
        // Throws where anything follows the value, as the key is then not one.
        reader.Read();
        return read;
    }
}
