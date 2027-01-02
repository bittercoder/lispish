using System.Numerics;

namespace Lispish;

// A type that Lispish names itself. Carrier is the .NET type of its values, if one holds them; Kinds are the values a
// method is chosen for by the name; Member says that a member of a .NET type can be written with it.
internal sealed record BuiltInType(string Name, Type? Carrier, BuiltinType?[]? Kinds = null, bool Member = false)
{
    private const string Own = "lispish/";

    public static readonly IReadOnlyDictionary<string, BuiltInType> All = new BuiltInType[]
    {
        new("Any", typeof(object), [null], Member: true),
        new("Object", typeof(object), Member: true),
        new("nil", typeof(object)),
        new("Nothing", typeof(void), Member: true),
        new("Integer", typeof(long), [BuiltinType.Int, BuiltinType.BigInt, BuiltinType.Byte], Member: true),
        new("Number", typeof(object),
        [
            BuiltinType.Int, BuiltinType.BigInt, BuiltinType.Byte, BuiltinType.Decimal, BuiltinType.Ratio, BuiltinType.Float,
            BuiltinType.Double
        ]),
        new("Byte", typeof(byte), [BuiltinType.Byte], Member: true),
        new("Int16", typeof(short), Member: true),
        new("Int32", typeof(int), Member: true),
        new("Int64", typeof(long), [BuiltinType.Int], Member: true),
        new("BigInteger", typeof(BigInteger), [BuiltinType.BigInt], Member: true),
        new("Ratio", typeof(RatioValue), [BuiltinType.Ratio]),
        new("Single", typeof(float), [BuiltinType.Float], Member: true),
        new("Double", typeof(double), [BuiltinType.Double], Member: true),
        new("Decimal", typeof(decimal), [BuiltinType.Decimal], Member: true),
        new("String", typeof(string), [BuiltinType.String], Member: true),
        new("Char", typeof(char), [BuiltinType.Char], Member: true),
        new("Boolean", typeof(bool), [BuiltinType.Boolean], Member: true),
        new("Guid", typeof(Guid), Member: true),
        new("DateTime", typeof(DateTime), Member: true),
        new("Keyword", typeof(KeywordValue), [BuiltinType.Keyword]),
        new("Symbol", typeof(Symbol), [BuiltinType.Symbol]),
        new("List", typeof(List), [BuiltinType.List]),
        new("Vector", typeof(VectorValue), [BuiltinType.Vector]),
        new("Set", typeof(SetValue), [BuiltinType.Set]),
        new("Map", typeof(MapValue), [BuiltinType.HashMap]),
        new("LazySeq", typeof(LazySeq), [BuiltinType.LazySeq]),
        new("Array", typeof(System.Array)),
        new("Seq", typeof(System.Collections.IEnumerable)),
        new("Function", null, [BuiltinType.Function]),
        new("Atom", null, [BuiltinType.Atom]),
        new("TRef", null, [BuiltinType.TRef]),
        new("Pid", null, [BuiltinType.Pid]),
        new("Ref", null, [BuiltinType.Ref]),
        new("Chan", null),
        new("Agent", null),
        new(DictionaryTypes.Name, null),
        new("Frame", null),
        new("GroupedFrame", null),
        new("Plan", null)
    }.ToDictionary(t => t.Name, StringComparer.Ordinal);

    // The .NET type that a name of Lispish's is another way to write, such as String. Integer is none, as it is long or
    // BigInteger.
    public static Type? Converted(string name) =>
        Named(name) is { Member: true, Carrier: { } carrier } found && found.Name == carrier.Name ? carrier : null;

    // Lispish's name for the values that a .NET type holds, where a member can be written with it.
    public static string? Holding(Type carrier) =>
        All.Values.FirstOrDefault(t => t.Member && t.Carrier == carrier && carrier != typeof(object))?.Name;

    // How many types a name is applied to, as in Map<String,Integer>.
    public static int ArgumentCount(string name) => name switch
    {
        "Map" or DictionaryTypes.Name => 2,
        "List" or "Vector" or "Set" or "LazySeq" or "Array" or "Seq" or "Atom" or "TRef" => 1,
        _ => 0
    };

    // What is wrong with how many types the built-in types in a written name are applied to; null if nothing is.
    public static string? WrongArguments(string written)
    {
        if (!TypeNames.TrySplitGeneric(written, out var definition, out var arguments)) return null;
        var name = definition[..definition.IndexOf('<')];
        var wanted = ArgumentCount(name);
        if (Named(name) is null || arguments.Count == wanted)
            return arguments.Select(WrongArguments).FirstOrDefault(w => w is not null);
        return wanted switch
        {
            2 => $"{name} takes a key type and a value type, as in {name}<String,Integer>.",
            1 => $"{name} takes the type of its items, as in {name}<String>.",
            _ => $"{name} takes no type arguments."
        };
    }

    /// <summary>The type that a name stands for, which may be written as <c>lispish/Name</c>.</summary>
    public static BuiltInType? Named(string name) =>
        All.GetValueOrDefault(name.StartsWith(Own, StringComparison.Ordinal) ? name[Own.Length..] : name);
}
