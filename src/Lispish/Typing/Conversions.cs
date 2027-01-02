using System.Collections.Immutable;
using System.Numerics;

namespace Lispish;

// One defconversion. A key is what tells its type's values apart as the program runs: a record, a union's module and
// name, or a .NET type. Where the program is only read, there are the names alone.
internal sealed record UserConversion(string From, string To, bool Explicit)
{
    public object? FromKey { get; init; }

    public object? ToKey { get; init; }

    // The module that declares each type, where it is a record or union and that is known.
    public string? FromModule { get; init; }

    public string? ToModule { get; init; }

    public SExprBase? Function { get; init; }

    public string Written { get; init; } = "";

    public SourcePosition At { get; init; }
}

// The conversions that a program, or an evaluator, has declared.
internal sealed class Conversions
{
    private ImmutableList<UserConversion> _all = [];

    public bool IsEmpty => _all.IsEmpty;

    public Conversions Copy() => new() { _all = _all };

    public void Add(UserConversion conversion) => ImmutableInterlocked.Update(ref _all, static (all, added) =>
        all.RemoveAll(c => Same(c, added)).Add(added), conversion);

    public UserConversion? Between(object from, object to) =>
        _all.Find(c => from.Equals(c.FromKey) && to.Equals(c.ToKey));

    // The one from the value's own type, or else from the union that it is a case of.
    public UserConversion? For(SExprBase value, TypeExpr to, bool explicitToo = false)
    {
        if (KeyOf(to) is { } key)
            foreach (var from in KeysOf(value))
                if (Between(from, key) is { } found && (explicitToo || !found.Explicit))
                    return found;

        // What is only read has the names alone.
        if (!_all.Exists(c => c.FromKey is null)) return null;
        var named = value switch
        {
            RecordValue record => record.Type.Name,
            IntValue or BigIntValue => "Integer",
            _ => Blame.TypeName(value)
        };
        var wanted = ImplicitConversion.NameOf(to);
        return _all.Find(c => c.FromKey is null && c.From == named && c.To == wanted && (explicitToo || !c.Explicit));
    }

    // By name, as before running. Two modules may each have a type of one name.
    public bool Declares((string Name, string? Module) from, (string Name, string? Module) to, bool explicitToo = false) =>
        _all.Exists(c => c.From == from.Name && c.To == to.Name && (explicitToo || !c.Explicit)
                         && Same(c.FromModule, from.Module) && Same(c.ToModule, to.Module));

    private static bool Same(string? one, string? other) => one is null || other is null || one == other;

    // Those that a value of the type may take: from the type itself, a case of the union or a class derived from it.
    public IEnumerable<UserConversion> Taking(object from, object to) => _all.Where(c => to.Equals(c.ToKey)
        && (from.Equals(c.FromKey)
            || c.FromKey is RecordType { Union: { } union } && from.Equals(UnionKey(union.Space, union.Name))
            || c.FromKey is Type derived && from is Type source && source.IsAssignableFrom(derived)));

    // The key tells two types of one name apart; the name is for a type that has none.
    public IEnumerable<UserConversion> ExplicitTo(string name, object? key)
    {
        var bare = Bare(name);
        return _all.Where(c => c.Explicit && (key is not null && c.ToKey is not null ? key.Equals(c.ToKey) : c.To == bare));
    }

    // Whether one of the text's is from a .NET type by another of its names, as String is of System.String.
    public bool DeclaresFrom(Type from, string to) =>
        _all.Exists(c => c.To == to && from.Equals(KeyOf(new NamedType(c.From))));

    public bool LeadsTo(string to)
    {
        if (IsEmpty) return false;
        var name = Bare(to);
        return _all.Exists(c => c.To == name);
    }

    // A type's name without the alias that it was written with.
    public static string Bare(string name) => name[(name.LastIndexOf('/') + 1)..];

    private static bool Same(UserConversion one, UserConversion other) =>
        one.FromKey is { } from && one.ToKey is { } to
            ? from.Equals(other.FromKey) && to.Equals(other.ToKey)
            : one.From == other.From && one.To == other.To;

    public static string UnionKey(string? module, string name) => $"{module}/{Bare(name)}";

    // Null for a type that no conversion can be to or from.
    public static object? KeyOf(TypeExpr type) => type switch
    {
        RunRecord { Arguments.Count: 0 } record => record.Record,
        DeclaredUnion { Arguments.Count: 0 } union => UnionKey(union.Module, union.Name),
        NamedType { Arguments.Count: 0, Name: "Integer" } => typeof(long),
        NamedType { Arguments.Count: 0 } named =>
            TypeRules.Find(named.Name) ?? (DotNet.TryFindType(named.Name, out var found) ? found : null),
        _ => null
    };

    private static IEnumerable<object> KeysOf(SExprBase value)
    {
        switch (value)
        {
            case RecordValue record:
                yield return record.Type;
                if (record.Type.Union is { } union) yield return UnionKey(union.Space, union.Name);
                break;
            case IntValue or BigIntValue:
                yield return typeof(long);
                break;
            case TypedValue typed:
                yield return typed.Type;
                break;
            case not NilValue when DotNet.Natural(value) is { } held:
                yield return held.GetType();
                break;
        }
    }
}
