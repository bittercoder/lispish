namespace Lispish;

/// <summary>A scope of name bindings, chained to the scope that encloses it.</summary>
public sealed class Environment(Environment? parent = null)
{
    private readonly Dictionary<string, SExprBase> _bindings = new();

    // Record types have names of their own, as some built-in types (list, int) share theirs with functions.
    private Dictionary<string, RecordType>? _types;

    public Environment? Parent { get; } = parent;

    /// <summary>Binds (or rebinds) a record type's name in this scope.</summary>
    public void DefineType(RecordType type) => (_types ??= new())[type.Name] = type;

    /// <summary>Finds a record type in this scope or the nearest enclosing one that has it.</summary>
    public bool TryLookupType(string name, out RecordType type)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
            if (scope._types is not null && scope._types.TryGetValue(name, out type!)) return true;
        type = null!;
        return false;
    }

    /// <summary>Binds (or rebinds) a name in this scope.</summary>
    public void Define(string name, SExprBase value) => _bindings[name] = value;

    /// <summary>Finds a name in this scope or the nearest enclosing one that has it.</summary>
    public bool TryLookup(string name, out SExprBase value)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
            if (scope._bindings.TryGetValue(name, out value!)) return true;
        value = null!;
        return false;
    }
}
