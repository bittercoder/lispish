using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;

namespace Lispish;

/// <summary>
/// A type made by <c>defrecord</c>. Types are compared by reference, so redefining a record makes a new type.
/// </summary>
public sealed class RecordType(string name, ImmutableArray<string> fields)
{
    public string Name { get; } = name;
    public ImmutableArray<string> Fields { get; } = fields;
}

/// <summary>An immutable instance of a <see cref="RecordType"/>.</summary>
public sealed record RecordValue(RecordType Type, ImmutableArray<SExprBase> Values) : SExprBase
{
    /// <summary>True for records of the same type with equal fields.</summary>
    public bool Equals(RecordValue? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || other.Type != Type) return false;
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("Records are nested too deeply to compare", default);

        for (var i = 0; i < Values.Length; i++)
            if (!Sequences.AreEqual(Values[i], other.Values[i])) return false;
        return true;
    }

    // Equal records have the same type. Their fields are left out, as hashing them could force a sequence.
    public override int GetHashCode() => Type.GetHashCode();

    public override string ToSyntax()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("A record is nested too deeply to print", Position);

        var text = new StringBuilder("#<").Append(Type.Name);
        for (var i = 0; i < Values.Length; i++)
            text.Append(" :").Append(Type.Fields[i]).Append(' ').Append(Values[i].ToSyntax());
        return text.Append('>').ToString();
    }

    public override string ToString() => ToSyntax();
}
