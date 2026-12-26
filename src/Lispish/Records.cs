using System.Text.Json;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;

namespace Lispish;

/// <summary>
/// A type made by <c>defrecord</c>. Types are compared by reference, so redefining a record makes a new type.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed class RecordType : LispType
{
    internal RecordType(string name, ImmutableArray<string> fields, ISequenceProtocol protocol) : base(name) =>
        (Fields, Protocol) = (fields, protocol);

    public ImmutableArray<string> Fields { get; }

    private static long _made;

    /// <summary>A number that no other record type has, to tell types of the same name apart in Lispish.</summary>
    internal long Id { get; } = Interlocked.Increment(ref _made);

    /// <summary>How the type's records are written, for a built-in type that has a form of its own.</summary>
    internal Func<RecordValue, string>? Printer { get; init; }

    /// <summary>The evaluator that made the type, which knows the methods that can make it a sequence.</summary>
    internal ISequenceProtocol Protocol { get; }
}

/// <summary>Finds out about record types that are sequences, which takes calls to Lispish methods.</summary>
internal interface ISequenceProtocol
{
    bool IsSequence(RecordType type);
    bool TryUncons(RecordValue record, out SExprBase first, out ISequence rest);
}

/// <summary>
/// An immutable instance of a <see cref="RecordType"/>. It always implements <see cref="ISequence"/>, but only counts
/// as a sequence while <see cref="IsSequence"/> is true, which it becomes when its type is given the methods.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record RecordValue(RecordType Type, ImmutableArray<SExprBase> Values) : SExprBase, ISequence
{
    internal override string KindName => Type.Name;

    internal override bool MayBeSequence => IsSequence;

    internal override bool TryWriteJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        if (IsSequence) return false;
        writer.WriteStartObject();
        for (var i = 0; i < Values.Length; i++)
        {
            writer.WritePropertyName(Type.Fields[i]);
            LispJson.WriteValue(writer, Values[i], options);
        }

        writer.WriteEndObject();
        return true;
    }

    public bool IsSequence => Type.Protocol.IsSequence(Type);

    /// <summary>Reads from the front by calling the type's <c>empty?</c>, <c>first</c> and <c>rest</c> methods.</summary>
    public bool TryUncons(out SExprBase first, out ISequence rest) =>
        Type.Protocol.TryUncons(this, out first, out rest);

    /// <summary>
    /// Sequences are equal when their items are. Other records are equal when they have the same type and equal fields.
    /// </summary>
    public bool Equals(RecordValue? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;
        if (IsSequence || other.IsSequence)
            return IsSequence && other.IsSequence && Sequences.AreEqual(this, other);
        if (other.Type != Type) return false;
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("Records are nested too deeply to compare", default);

        for (var i = 0; i < Values.Length; i++)
            if (!Sequences.AreEqual(Values[i], other.Values[i])) return false;
        return true;
    }

    // Equal records may differ in type and fields (sequences), and a type can become a sequence at any time. One hash
    // code for all of them stays right either way, runs no Lispish code, and matches sequences nested in lists.
    public override int GetHashCode() => Sequences.HashCodeOfAny;

    public override string ToSyntax()
    {
        if (IsSequence) return Sequences.ToSyntax(this);
        if (Type.Printer is { } print) return print(this);
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("A record is nested too deeply to print", Position);

        var text = new StringBuilder("#<").Append(Type.Name);
        for (var i = 0; i < Values.Length; i++)
            text.Append(" :").Append(Type.Fields[i]).Append(' ').Append(Values[i].ToSyntax());
        return text.Append('>').ToString();
    }
}
