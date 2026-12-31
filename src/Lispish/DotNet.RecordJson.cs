using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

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
            try
            {
                value = ReadAs(ref reader, owner.Types[field]?.Type, owner, options);
            }
            catch (JsonException)
            {
                // An item inside a collection is of another type.
                throw WrongJson(null);
            }

            // A property of type object is given .NET's own value, where there is one.
            if (typeof(T) != typeof(object) && value is T lisp) return lisp;
            return Natural(value) switch
            {
                T natural => natural,
                null => default!,
                long n when typeof(T) == typeof(BigInteger) || typeof(T) == typeof(BigInteger?) => (T)(object)new BigInteger(n),
                _ => throw WrongJson(value)
            };
        }

        private EvalException WrongJson(SExprBase? value)
        {
            var (name, type) = (owner.Fields[field], owner.Types[field]?.Type ?? TypeExpr.Any);
            return RecordFaults.Of(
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
        switch (type)
        {
            case BoundedType bounded:
                return ReadAs(ref reader, bounded.Type, owner, options);
            case WhereType where:
                return ReadAs(ref reader, where.Type, owner, options);
            case UnionType union when union.Choices.Where(c => !c.Equals(TypeExpr.Nil)).ToList() is [var one]:
                return ReadAs(ref reader, one, owner, options);
            case ValuesType values when values.Values.All(v => v.Value is KeywordValue or NilValue)
                                        && reader.TokenType == JsonTokenType.String:
                return new KeywordValue(reader.GetString()!.TrimStart(':'));
            case DeclaredType { Record: { } record }:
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
            case "List" or "Seq" when token == JsonTokenType.StartArray:
                return new List(ReadItems(ref reader, _ => first, owner, options));
            case "Vector" when token == JsonTokenType.StartArray:
                return VectorValue.Of(ReadItems(ref reader, _ => first, owner, options));
            case "LazySeq" when token == JsonTokenType.StartArray:
                var made = new List(ReadItems(ref reader, _ => first, owner, options));
                return new LazySeq(() => made);
            case "Ratio" when token == JsonTokenType.String && reader.GetString()!.Split('/') is [var top, var bottom]
                              && BigInteger.TryParse(top, CultureInfo.InvariantCulture, out var numerator)
                              && BigInteger.TryParse(bottom, CultureInfo.InvariantCulture, out var denominator)
                              && !denominator.IsZero:
                return Numbers.Ratio(numerator, denominator);
            case "Set" when token == JsonTokenType.StartArray:
                return new SetValue([.. ReadItems(ref reader, _ => first, owner, options)]);
            case "Array" when token == JsonTokenType.StartArray:
                var items = ReadItems(ref reader, _ => first, owner, options);
                var element = first is null ? typeof(object) : TypeRules.Carry(first).Carrier;
                // Items that do not fit are left as a list, which the field then refuses.
                return TryConvert(new List(items), element.MakeArrayType(), out var array)
                    ? new DotNetObject(array.Value!)
                    : new List(items);
            case "Map" when token == JsonTokenType.StartObject:
                var (keys, values) = named.Arguments.Count == 2 ? (first, named.Arguments[1]) : (null, null);
                return ReadMap(ref reader, key => ReadKey(key, keys, owner, options), _ => values, owner, options);
            case "Keyword" when token == JsonTokenType.String:
                return new KeywordValue(reader.GetString()!);
            case "Symbol" when token == JsonTokenType.String:
                return new Symbol(reader.GetString()!);
            // Larger than a long can be written for an Integer, so it can be read.
            case "BigInteger" or "Integer" when token == JsonTokenType.Number:
                using (var number = JsonDocument.ParseValue(ref reader))
                    return Numbers.Integer(BigInteger.Parse(number.RootElement.GetRawText(), CultureInfo.InvariantCulture));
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
            case JsonTokenType.Null: return NilValue.Instance;
            case JsonTokenType.True: return BooleanValue.True;
            case JsonTokenType.False: return BooleanValue.False;
            case JsonTokenType.String: return new StringValue(reader.GetString()!);
            case JsonTokenType.StartArray: return VectorValue.Of(ReadItems(ref reader, _ => null, owner, options));
            case JsonTokenType.StartObject:
                return ReadMap(ref reader, key => new StringValue(key), _ => null, owner, options);
            default:
                if (reader.TryGetInt64(out var whole)) return Numbers.Int(whole);
                using (var number = JsonDocument.ParseValue(ref reader))
                {
                    var text = number.RootElement.GetRawText();
                    return text.AsSpan().IndexOfAny('.', 'e', 'E') < 0
                        ? Numbers.Integer(BigInteger.Parse(text, CultureInfo.InvariantCulture))
                        : new DoubleValue(number.RootElement.GetDouble());
                }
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
        UnionType union when union.Choices.Where(c => !c.Equals(TypeExpr.Nil)).ToList() is [var one] => Unwrapped(one),
        _ => type
    };

    private static bool IsNumeric(Type type) =>
        type == typeof(BigInteger) || Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal;

    // A key is written as its text, which for a number is the number.
    private static SExprBase ReadKey(string key, TypeExpr? type, RecordType owner, JsonSerializerOptions options)
    {
        // An enum's own value is written as a key as it prints, such as :red, and a keyword as its name.
        if (type is NamedType named && TryFindType(named.Name, out var found) && found.IsEnum && key.StartsWith(':'))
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
        return ReadAs(ref reader, target, owner, options);
    }
}
