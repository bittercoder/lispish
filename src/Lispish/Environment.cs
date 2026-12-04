namespace Lispish;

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
    private Dictionary<string, SExprBase>? _bindings;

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
    public void Define(string name, SExprBase value)
    {
        if (_bindings is not null)
        {
            _bindings[name] = value;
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
            _bindings = new Dictionary<string, SExprBase>(MaxLinear * 2);
            for (var i = 0; i < _count; i++) _bindings[_names![i]] = _values![i];
            (_names, _values, _count) = (null, null, 0);
            _bindings[name] = value;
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

    /// <summary>Finds a name in this scope or the nearest enclosing one that has it.</summary>
    public bool TryLookup(string name, out SExprBase value)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._bindings is not null)
            {
                if (scope._bindings.TryGetValue(name, out value!)) return true;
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
