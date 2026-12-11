namespace Lispish;

/// <summary>What a scope was made for: not a call, a call of a named function or macro, or a call of a lambda.</summary>
internal enum Frame : byte { None, Call, Lambda }

/// <summary>A binding in a scope that holds many, so that code which found it once can read it again directly.</summary>
internal sealed class Cell(Environment owner, SExprBase value)
{
    public readonly Environment Owner = owner;
    public SExprBase Value = value;

    public void S()
    {
        
    }
}

/// <summary>A scope of name bindings, chained to the scope that encloses it.</summary>
public sealed class Environment(Environment? parent = null)
{
    // A function's scope holds a few parameters, so bindings start in two small arrays that are searched in order,
    // which costs far less to create and search than a dictionary. A scope that grows past this, such as the global
    // one, moves to a dictionary.
    private const int MaxLinear = 8;

    private string[]? _names;
    private SExprBase[]? _values;
    private int _count;
    private Dictionary<string, Cell>? _bindings;

    // Record types have names of their own, as some built-in types (list, int) share theirs with functions.
    private Dictionary<string, RecordType>? _types;

    // Short names given to .NET types by import.
    private Dictionary<string, string>? _aliases;

    public Environment? Parent { get; } = parent;

    /// <summary>Gives a .NET type another name in this scope.</summary>
    public void DefineAlias(string name, string type) => (_aliases ??= new())[name] = type;

    /// <summary>The type's name that an alias stands for, in this scope or the nearest enclosing one.</summary>
    public bool TryLookupAlias(string name, out string type)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
            if (scope._aliases is not null && scope._aliases.TryGetValue(name, out type!)) return true;
        type = null!;
        return false;
    }

    /// <summary>The aliases known in this scope and those around it.</summary>
    public IEnumerable<string> AliasNames()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        for (var scope = this; scope is not null; scope = scope.Parent)
            if (scope._aliases is not null) all.UnionWith(scope._aliases.Keys);
        return all;
    }

    /// <summary>Whether this is the scope holding the arguments of a call, and of what.</summary>
    internal Frame Frame { get; init; }

    /// <summary>
    /// The scope in which the function or macro being run here was defined, or this scope if none is being run. A
    /// lambda is part of what it is written in, so it is passed over, unless there is nothing around it.
    /// </summary>
    internal Environment DefinitionScope()
    {
        var outsideLambda = this;
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope.Frame == Frame.Lambda) outsideLambda = scope.Parent!;
            else if (scope.Frame == Frame.Call) return scope.Parent!;
        }

        return outsideLambda;
    }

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

    /// <summary>The names bound in this scope and those around it. A shadowed name is given once.</summary>
    public IEnumerable<(string Name, SExprBase Value)> Bindings()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._bindings is not null)
            {
                foreach (var (name, cell) in scope._bindings)
                    if (seen.Add(name)) yield return (name, cell.Value);
                continue;
            }

            for (var i = 0; i < scope._count; i++)
                if (seen.Add(scope._names![i])) yield return (scope._names[i], scope._values![i]);
        }
    }

    /// <summary>The names of the record types known in this scope and those around it.</summary>
    public IEnumerable<string> TypeNames()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        for (var scope = this; scope is not null; scope = scope.Parent)
            if (scope._types is not null) all.UnionWith(scope._types.Keys);
        return all;
    }

    /// <summary>Binds (or rebinds) a name in this scope.</summary>
    public void Define(string name, SExprBase value)
    {
        if (_bindings is not null)
        {
            DefineInDictionary(name, value);
            return;
        }

        var index = IndexOf(name);
        if (index >= 0)
        {
            _values![index] = value;
            return;
        }

        if (_count == MaxLinear)
        {
            _bindings = new Dictionary<string, Cell>(MaxLinear * 2);
            for (var i = 0; i < _count; i++) DefineInDictionary(_names![i], _values![i]);
            (_names, _values, _count) = (null, null, 0);
            DefineInDictionary(name, value);
            return;
        }

        if (_names is null)
        {
            _names = new string[4];
            _values = new SExprBase[4];
        }
        else if (_count == _names.Length)
        {
            Array.Resize(ref _names, MaxLinear);
            Array.Resize(ref _values, MaxLinear);
        }

        _names[_count] = name;
        _values![_count++] = value;
    }

    private void DefineInDictionary(string name, SExprBase value)
    {
        if (_bindings!.TryGetValue(name, out var cell)) cell.Value = value;
        else _bindings[name] = new Cell(this, value);
    }

    /// <summary>
    /// Finds a symbol's name in this scope or the nearest enclosing one that has it. The outermost scope is where
    /// most names are found, so the symbol remembers the binding it found there. Scopes inside are always searched
    /// first, so a name defined in one later still takes precedence.
    /// </summary>
    internal bool TryLookup(Symbol symbol, out SExprBase value)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._bindings is not null)
            {
                if (scope.Parent is null)
                {
                    if (symbol.GlobalCell is { } known && known.Owner == scope)
                    {
                        value = known.Value;
                        return true;
                    }

                    if (scope._bindings.TryGetValue(symbol.Name, out var cell))
                    {
                        symbol.GlobalCell = cell;
                        value = cell.Value;
                        return true;
                    }

                    continue;
                }

                if (scope._bindings.TryGetValue(symbol.Name, out var found))
                {
                    value = found.Value;
                    return true;
                }

                continue;
            }

            var index = scope.IndexOf(symbol.Name);
            if (index >= 0)
            {
                value = scope._values![index];
                return true;
            }
        }

        value = null!;
        return false;
    }

    /// <summary>Finds a name in this scope or the nearest enclosing one that has it.</summary>
    public bool TryLookup(string name, out SExprBase value)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._bindings is not null)
            {
                if (scope._bindings.TryGetValue(name, out var cell))
                {
                    value = cell.Value;
                    return true;
                }

                continue;
            }

            var index = scope.IndexOf(name);
            if (index >= 0)
            {
                value = scope._values![index];
                return true;
            }
        }

        value = null!;
        return false;
    }

    private int IndexOf(string name)
    {
        var names = _names;
        for (var i = 0; i < _count; i++)
        {
            var candidate = names![i];
            if ((object)candidate == name || candidate == name) return i;
        }

        return -1;
    }
}
