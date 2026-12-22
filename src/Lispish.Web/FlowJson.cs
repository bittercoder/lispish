using System.Numerics;
using System.Text.Json;
using Lispish;

namespace Lispish.Web;

/// <summary>Lispish data as JSON. A keyword or symbol is its name without the colon, so a map reads as an object.</summary>
public static class FlowJson
{
    public static string Serialize(SExprBase value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) Write(writer, value);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    public static void Write(Utf8JsonWriter writer, SExprBase value)
    {
        switch (value)
        {
            case NilValue: writer.WriteNullValue(); break;
            case BooleanValue b: writer.WriteBooleanValue(b.Value); break;
            case IntValue i: writer.WriteNumberValue(i.Value); break;
            case BigIntValue big: writer.WriteRawValue(big.Value.ToString()); break;
            case DoubleValue d when double.IsFinite(d.Value): writer.WriteNumberValue(d.Value); break;
            case FloatValue f when float.IsFinite(f.Value): writer.WriteNumberValue(f.Value); break;
            case DecimalValue m: writer.WriteNumberValue(m.Value); break;
            case ByteValue by: writer.WriteNumberValue(by.Value); break;
            case StringValue s: writer.WriteStringValue(s.Value); break;
            case KeywordValue or Symbol or CharacterValue: writer.WriteStringValue(Text(value)); break;
            case MapValue map:
                writer.WriteStartObject();
                foreach (var (key, item) in map.Items)
                {
                    writer.WritePropertyName(Text(key));
                    Write(writer, item);
                }

                writer.WriteEndObject();
                break;
            case SetValue set: WriteAll(writer, set.Items); break;
            case VectorValue vector: WriteAll(writer, vector.Items); break;
            case List list: WriteAll(writer, list); break;
            default: writer.WriteStringValue(value.ToSyntax()); break; // a function, an atom, a number that JSON has no form for
        }
    }

    private static void WriteAll(Utf8JsonWriter writer, IEnumerable<SExprBase> items)
    {
        writer.WriteStartArray();
        foreach (var item in items) Write(writer, item);
        writer.WriteEndArray();
    }

    private static string Text(SExprBase value) => value switch
    {
        KeywordValue k => k.Name,
        Symbol s => s.Name,
        StringValue s => s.Value,
        CharacterValue c => c.Value.ToString(),
        _ => value.ToSyntax()
    };
}
