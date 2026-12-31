namespace Lispish;

/// <summary>A file that declared itself a module: a scope of its own, and the bindings of it that others may use.</summary>
internal sealed class Module(
    string name, string path, Environment scope, IReadOnlyDictionary<string, Cell> exports,
    IReadOnlyDictionary<string, string> types)
{
    public string Name { get; } = name;
    public string Path { get; } = path;
    public Environment Scope { get; } = scope;
    public IReadOnlyDictionary<string, Cell> Exports { get; } = exports;

    /// <summary>The .NET types that are exported, such as classes, by the names that stand for them.</summary>
    public IReadOnlyDictionary<string, string> Types { get; } = types;

    /// <summary>The declarations of the unions, and the records, that are exported as types, by name.</summary>
    public Dictionary<string, TypeDef> Declarations { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, RecordType> Records { get; } = new(StringComparer.Ordinal);

    /// <summary>Every name that is exported.</summary>
    public IEnumerable<string> ExportedNames => Exports.Keys.Union(Types.Keys).Union(Declarations.Keys);
}
