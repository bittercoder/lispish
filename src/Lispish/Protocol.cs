using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>A named group of generic functions, made by <c>defprotocol</c>. It is equal only to itself.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record ProtocolValue : AtomBase
{
    internal override string KindName => "Protocol";

    internal ProtocolValue(string name, ImmutableArray<GenericFunction> functions) =>
        (Name, Functions) = (name, functions);

    public string Name { get; }

    /// <summary>What it is for, if that was written.</summary>
    public string? Doc { get; init; }
    public ImmutableArray<GenericFunction> Functions { get; }

    public bool Equals(ProtocolValue? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);

    public override string ToSyntax() => $"#<protocol {Name}>";
}
