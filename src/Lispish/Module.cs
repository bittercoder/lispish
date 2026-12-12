namespace Lispish;

/// <summary>A file that declared itself a module: a scope of its own, and the bindings of it that others may use.</summary>
internal sealed class Module(string name, string path, Environment scope, IReadOnlyDictionary<string, Cell> exports)
{
    public string Name { get; } = name;
    public string Path { get; } = path;
    public Environment Scope { get; } = scope;
    public IReadOnlyDictionary<string, Cell> Exports { get; } = exports;
}
