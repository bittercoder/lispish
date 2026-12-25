namespace Lispish;

/// <summary>
/// Something kept with a record that is not part of what it is: records that differ only in this are still equal.
/// </summary>
internal readonly struct Aside<T>(T value) : IEquatable<Aside<T>>
{
    public T Value { get; } = value;
    public bool Equals(Aside<T> other) => true;
    public override bool Equals(object? obj) => obj is Aside<T>;
    public override int GetHashCode() => 0;
}
