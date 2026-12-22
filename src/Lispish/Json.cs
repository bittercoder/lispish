using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lispish;

/// <summary>
/// How System.Text.Json writes Lispish's values, wherever one reaches it, as in a web response or an <c>object</c>
/// parameter: as the data they hold, without the interpreter's own fields. A map or record is an object, a list or other
/// sequence is an array, a keyword or symbol is its name, and a value with no JSON form, such as a function, is the
/// text it prints as. Every concrete type of value has to name this, as the attribute is not inherited.
/// </summary>
internal sealed class LispJson : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeof(SExprBase).IsAssignableFrom(typeToConvert);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert))!;

    [System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
    private sealed class Converter<T> : JsonConverter<T> where T : SExprBase
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException($"JSON cannot be read as a {typeof(T).Name}");

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            WriteValue(writer, value, options);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WritePropertyName(Name(value));
    }

    private static void WriteValue(Utf8JsonWriter writer, SExprBase value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case NilValue: writer.WriteNullValue(); break;
            case BooleanValue b: writer.WriteBooleanValue(b.Value); break;
            case IntValue i: writer.WriteNumberValue(i.Value); break;
            case BigIntValue big: writer.WriteRawValue(big.Value.ToString(CultureInfo.InvariantCulture)); break;
            case DoubleValue d when double.IsFinite(d.Value): writer.WriteNumberValue(d.Value); break;
            case FloatValue f when float.IsFinite(f.Value): writer.WriteNumberValue(f.Value); break;
            case DecimalValue m: writer.WriteNumberValue(m.Value); break;
            case ByteValue b: writer.WriteNumberValue(b.Value); break;
            case StringValue or KeywordValue or Symbol or CharacterValue: writer.WriteStringValue(Name(value)); break;
            case DotNetObject o: JsonSerializer.Serialize(writer, o.Value, o.Value.GetType(), options); break;
            case TypedValue { Value: null }: writer.WriteNullValue(); break;
            case TypedValue t: JsonSerializer.Serialize(writer, t.Value, t.Type, options); break;
            case PairValue pair: WriteAll(writer, [pair.First, pair.Second], options); break;
            case MapValue map:
                writer.WriteStartObject();
                foreach (var (key, item) in map.Items)
                {
                    writer.WritePropertyName(Name(key));
                    WriteValue(writer, item, options);
                }

                writer.WriteEndObject();
                break;
            case SetValue set: WriteAll(writer, set.Items, options); break;
            case RecordValue { IsSequence: false } record:
                writer.WriteStartObject();
                for (var i = 0; i < record.Values.Length; i++)
                {
                    writer.WritePropertyName(record.Type.Fields[i]);
                    WriteValue(writer, record.Values[i], options);
                }

                writer.WriteEndObject();
                break;
            case ISequence sequence: WriteAll(writer, Items(sequence), options); break;
            default: writer.WriteStringValue(value.ToSyntax()); break;
        }
    }

    // The writer refuses to go past its greatest depth, so data that holds itself stops with an error.
    private static void WriteAll(Utf8JsonWriter writer, IEnumerable<SExprBase> items, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in items) WriteValue(writer, item, options);
        writer.WriteEndArray();
    }

    private static IEnumerable<SExprBase> Items(ISequence sequence)
    {
        while (sequence.TryUncons(out var first, out var rest))
        {
            yield return first;
            sequence = rest;
        }
    }

    private static string Name(SExprBase value) => value switch
    {
        KeywordValue k => k.Name,
        Symbol s => s.Name,
        StringValue s => s.Value,
        CharacterValue c => c.Value.ToString(),
        _ => value.ToSyntax()
    };
}
