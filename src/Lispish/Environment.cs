namespace Lispish;

/// <summary>A scope of name bindings, chained to the scope that encloses it.</summary>
public sealed class Environment(Environment? parent = null)
{
    private readonly Dictionary<string, SExprBase> _bindings = new();

    public Environment? Parent { get; } = parent;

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
