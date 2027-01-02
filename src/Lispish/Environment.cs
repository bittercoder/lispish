using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Lispish;

/// <summary>What an extension's Lispish is about to do to the language's scope.</summary>
internal enum Taking { Value, Type, Change, TypeAlias, ModuleAlias }

/// <summary>What a scope was made for: not a call, a call of a named function or macro, or a call of a lambda.</summary>
internal enum Frame : byte { None, Call, Lambda }

/// <summary>A binding in a scope that holds many, so that code which found it once can read it again directly.</summary>
internal sealed class Cell(Environment owner, SExprBase value)
{
    public readonly Environment Owner = owner;
    public SExprBase Value = value;

    // The type that def declared for the name, which set! holds a new value to.
    public DeclaredParameter? Declared;

    private WeakReference<Cell>? _weak;

    /// <summary>One weak reference to this binding, for all that remember it.</summary>
    public WeakReference<Cell> Weak => _weak ??= new(this);
}

/// <summary>The class that methods were written in, which is only known once it has been made.</summary>
internal sealed class ClassScope
{
    public Type? Type { get; set; }
}

/// <summary>
/// A scope of name bindings, chained to the scope that encloses it. It may be used from several threads at once, as
/// .NET may call a Lispish function from any of them.
/// </summary>
// Names are looked up far more often than they are bound, so looking up takes no lock. Writers lock the scope, and
// make each change visible in one step: a reader sees the scope as it was before or after.
public sealed class Environment(Environment? parent = null)
{
    // Most scopes hold a few names. The first is in two fields, as a let makes a scope for each name, and more are in two
    // small arrays searched in order, which cost far less to make and search than a dictionary. A scope that grows past
    // this many, such as the global one, moves to a dictionary.
    private const int MaxLinear = 8;

    // The count is raised only after the name and value it takes in have been written, so it is read first.
    private string? _name;
    private SExprBase? _value; // cleared once the values are in an array, so as not to keep the first one alive

    // May be shared, such as by every call of a function, so an element within the count is never written, and a shared
    // array is full, so that adding a name copies it first.
    private string[]? _names;
    private SExprBase[]? _values;
    private volatile int _count;
    private volatile ConcurrentDictionary<string, Cell>? _bindings;

    // Fields that most scopes leave unset, held in a second object so that a scope stays small.
    private sealed class Rare
    {
        // Record types have names of their own, as some built-in types (list, int) share theirs with functions.
        public ConcurrentDictionary<string, RecordType>? Types;

        // What the names of unions are declared as.
        public ConcurrentDictionary<string, TypeDef>? Declarations;

        // Short names given to .NET types by import.
        public ConcurrentDictionary<string, string>? Aliases;

        // Modules that a name has been given to by require, so that a name no module exports can be told apart.
        public ConcurrentDictionary<string, Module>? Modules;

        // The modules that have been required, by their own names, which module/Type is written with.
        public ConcurrentDictionary<string, Module>? Required;

        // Namespaces imported for their extension methods. Replaced rather than changed, so reading takes no lock.
        public volatile ImportSet? Imports;

        public string? ModuleName;
        public string? PackageFile;
        public ClassScope? Class;
        public (MacroValue Macro, List Call)? Expanding;

        // What the outermost scope keeps for all those inside it: the names of special forms that have been bound, and
        // who to ask before a name is taken.
        public BoundForms? Forms;
        public Func<string, Taking, object?, bool>? MayDefine;
    }

    private Rare? _rare;

    private Rare Extras => LazyInitializer.EnsureInitialized(ref _rare);

    public Environment? Parent { get; } = parent;

    /// <summary>Set for the scope of what a program defines, which is inside that of the language's own names.</summary>
    internal bool IsProgramTop { get; init; }

    /// <summary>Whether this is a scope that every process shares: the language's, or the program's top level.</summary>
    internal bool IsTop => Parent is null || IsProgramTop;

    /// <summary>Set for a scope that recur cannot go out of, to the function or loop around it.</summary>
    internal bool EndsRecur { get; set; }

    /// <summary>Imports a .NET namespace in this scope.</summary>
    public void Import(string space)
    {
        var rare = Extras;
        lock (this) rare.Imports = (rare.Imports ?? ImportSet.Empty).With(space);
    }

    /// <summary>The namespaces imported in this scope and those around it, in order of name.</summary>
    public string[] Imports() => [.. ImportsInScope.Spaces];

    internal ImportSet ImportsInScope
    {
        get
        {
            var found = ImportSet.Empty;
            for (var scope = this; scope is not null; scope = scope.Parent)
                if (scope._rare?.Imports is { } imports) found = found.Union(imports);
            return found;
        }
    }

    /// <summary>The name of the module this scope is part of, or null if it is not part of one.</summary>
    internal string? ModuleName
    {
        get
        {
            for (var scope = this; scope is not null; scope = scope.Parent)
                if (scope._rare?.ModuleName is { } found) return found;
            return null;
        }
        init
        {
            if (value is not null) Extras.ModuleName = value;
        }
    }

    /// <summary>The package's path of the file whose module this scope is part of, or null if it is not one's.</summary>
    internal string? PackageFile
    {
        get
        {
            for (var scope = this; scope is not null; scope = scope.Parent)
                if (scope._rare?.PackageFile is { } found) return found;
            return null;
        }
        init
        {
            if (value is not null) Extras.PackageFile = value;
        }
    }

    /// <summary>The class whose method this scope is part of, or null if it is not part of one.</summary>
    internal ClassScope? Class
    {
        get
        {
            for (var scope = this; scope is not null; scope = scope.Parent)
                if (scope._rare?.Class is { } found) return found;
            return null;
        }
        init
        {
            if (value is not null) Extras.Class = value;
        }
    }

    /// <summary>The .NET type that this scope itself, not one around it, gives a name to.</summary>
    internal bool TryGetOwnAlias(string name, out string type)
    {
        type = null!;
        return _rare?.Aliases?.TryGetValue(name, out type!) == true;
    }

    /// <summary>Makes <c>alias/name</c> the way to write the names a module exports, in this scope.</summary>
    internal void DefineModuleAlias(string alias, Module module)
    {
        if (Refuses(alias, Taking.ModuleAlias, module)) return;
        LazyInitializer.EnsureInitialized(ref Extras.Modules)[alias] = module;
    }

    /// <summary>The module that an alias stands for, in this scope or the nearest enclosing one.</summary>
    internal bool TryLookupModuleAlias(string alias, out Module module)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
            if (scope._rare?.Modules?.TryGetValue(alias, out module!) == true) return true;
        module = null!;
        return false;
    }

    /// <summary>Makes <c>module/Type</c> a way to write the types that a required module exports, in this scope.</summary>
    internal void DefineRequired(Module module)
    {
        if (!IsGuarded) LazyInitializer.EnsureInitialized(ref Extras.Required)[module.Name] = module;
    }

    // Asked only once a name has been found nowhere else, so that an alias or a definition of the same spelling wins.
    private bool TryLookupQualified(string name, out Module module, out string member)
    {
        module = null!;
        member = null!;
        var slash = name.IndexOf('/');
        if (slash <= 0 || slash == name.Length - 1) return false;

        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._rare?.Required is not { } required) continue;
            var prefix = name[..slash];
            if (TryLookupModuleAlias(prefix, out _)) return false;
            if (!required.TryGetValue(prefix, out module!)) continue;
            member = name[(slash + 1)..];
            return true;
        }

        return false;
    }

    /// <summary>The module of a module/Type, where the module exports a type by that name.</summary>
    internal bool TryLookupQualifiedModule(string name, out Module module, out string member) =>
        TryLookupQualified(name, out module, out member)
        && (module.Types.ContainsKey(member) || module.Records.ContainsKey(member) || module.Declarations.ContainsKey(member));

    // The values that stand for a type, or ask for one. A module's name gives no others.
    private bool TryLookupQualifiedType(string name, out SExprBase value)
    {
        value = null!;
        if (!TryLookupQualified(name, out var module, out var member)
            || !module.Exports.TryGetValue(member, out var cell)) return false;
        value = cell.Value;
        if (value is TypeAliasValue or ProtocolValue) return true;
        return member.EndsWith('?')
               && (module.Scope.OwnType(member[..^1]) is not null || module.Scope.OwnDeclaration(member[..^1]) is not null);
    }

    /// <summary>
    /// The binding this scope holds for a name, which others can be given too, so that they see it change. Null if
    /// the scope has no such name of its own.
    /// </summary>
    internal Cell? OwnCell(string name)
    {
        lock (this)
        {
            EnsureDictionary();
            return _bindings!.GetValueOrDefault(name);
        }
    }

    /// <summary>
    /// Binds a name in this scope to another scope's binding. Defining the name here afterwards makes a binding of its
    /// own, and leaves the other's as it was.
    /// </summary>
    internal void Link(string name, Cell cell)
    {
        // A binding linked again is not replaced, as when two extensions require one module.
        if (_bindings?.GetValueOrDefault(name) != cell && Refuses(name)) return;
        NoteBinding(FormRegistry.IdOf(name));
        lock (this)
        {
            EnsureDictionary();
            _bindings![name] = cell;
        }
    }

    // Bindings are held in a dictionary of cells, which others can share, instead of the arrays a scope starts with.
    private void EnsureDictionary()
    {
        if (_bindings is not null) return;
        var count = _count;
        // A reader part way through a lone binding can follow it to an array, but not to the dictionary.
        if (count == 1 && _names is null) MoveToArrays();
        var all = new ConcurrentDictionary<string, Cell>();
        for (var i = 0; i < count; i++) DefineInDictionary(all, NameAt(i), ValueAt(i));
        _bindings = all;
    }

    /// <summary>Gives a .NET type another name in this scope.</summary>
    public void DefineAlias(string name, string type)
    {
        if (Refuses(name, Taking.TypeAlias, type)) return;
        LazyInitializer.EnsureInitialized(ref Extras.Aliases)[name] = type;
    }

    /// <summary>The type's name that an alias stands for, in this scope or the nearest enclosing one.</summary>
    public bool TryLookupAlias(string name, out string type)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
            if (scope._rare?.Aliases?.TryGetValue(name, out type!) == true) return true;
        type = null!;
        return TryLookupQualified(name, out var module, out var member) && module.Types.TryGetValue(member, out type!);
    }

    /// <summary>The aliases known in this scope and those around it.</summary>
    public IEnumerable<string> AliasNames()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        for (var scope = this; scope is not null; scope = scope.Parent)
            if (scope._rare?.Aliases is { } aliases) all.UnionWith(aliases.Keys);
        return all;
    }

    /// <summary>Whether this is the scope holding the arguments of a call, and of what.</summary>
    internal Frame Frame { get; init; }

    // For the scope of a call of a function: the function, the call as it was written, which apply and calls from C#
    // don't have, and where the call was. raise-error reads them to blame what the caller wrote for a parameter.
    internal ClosureValue? Closure { get; init; }
    internal List? Call { get; init; }
    internal SourcePosition CalledAt { get; init; }

    // For the scope a macro's body runs in: the macro and the call of it, so that raise-error can blame what was written.
    internal (MacroValue Macro, List Call)? Expanding
    {
        get => _rare?.Expanding;
        init => Extras.Expanding = value;
    }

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
    public void DefineType(RecordType type) => DefineType(type.Name, type);

    // Under another name, as require gives it.
    internal void DefineType(string name, RecordType type)
    {
        if (Refuses(name, Taking.Type)) return;
        LazyInitializer.EnsureInitialized(ref Extras.Types)[name] = type;
        _rare?.Declarations?.TryRemove(name, out _);
    }

    internal RecordType? OwnType(string name) => _rare?.Types?.GetValueOrDefault(name);

    /// <summary>Gives a name the declaration of a type in this scope.</summary>
    internal void DefineDeclaration(string name, TypeDef declaration)
    {
        if (Refuses(name, Taking.Type)) return;
        LazyInitializer.EnsureInitialized(ref Extras.Declarations)[name] = declaration;
    }

    internal TypeDef? OwnDeclaration(string name) => _rare?.Declarations?.GetValueOrDefault(name);

    /// <summary>The declaration that a name has in this scope or the nearest enclosing one, or null.</summary>
    internal TypeDef? LookupDeclaration(string name)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope.OwnDeclaration(name) is { } found) return found;
            // A nearer type of the name, such as a class, is what it means.
            if (scope.TryGetOwnAlias(name, out _) || scope.OwnType(name) is not null) return null;
        }

        return TryLookupQualified(name, out var module, out var member) ? module.Declarations.GetValueOrDefault(member) : null;
    }

    /// <summary>
    /// Asked before the outermost scope takes or changes a name, or an alias, while an extension's Lispish loads: if it
    /// says no, that is passed over. However it comes about, it comes here.
    /// </summary>
    internal Func<string, Taking, object?, bool>? MayDefine
    {
        set => Extras.MayDefine = value;
    }

    /// <summary>Whether something is asked before a name is given here, and says for itself why one cannot be.</summary>
    internal bool IsGuarded => Parent is null && _rare?.MayDefine is not null;

    private bool Refuses(string name, Taking taking = Taking.Value, object? meaning = null) =>
        Parent is null && _rare?.MayDefine?.Invoke(name, taking, meaning) == false;

    private Environment Root
    {
        get
        {
            var scope = this;
            while (scope.Parent is { } outer) scope = outer;
            return scope;
        }
    }

    /// <summary>Finds a record type in this scope or the nearest enclosing one that has it.</summary>
    public bool TryLookupType(string name, out RecordType type)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
            if (scope._rare?.Types?.TryGetValue(name, out type!) == true) return true;
        type = null!;
        return TryLookupQualified(name, out var module, out var member) && module.Records.TryGetValue(member, out type!);
    }

    /// <summary>
    /// The names bound in the scopes around a function, without the top scopes, which every process shares anyway.
    /// A shadowed name is given once.
    /// </summary>
    internal IEnumerable<(string Name, SExprBase Value)> Captured()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var scope = this; scope is { IsTop: false }; scope = scope.Parent)
        {
            if (scope._bindings is not null)
            {
                foreach (var (name, cell) in scope._bindings)
                    if (seen.Add(name)) yield return (name, cell.Value);
                continue;
            }

            var count = scope._count;
            for (var i = 0; i < count; i++)
                if (seen.Add(scope.NameAt(i))) yield return (scope.NameAt(i), scope.ValueAt(i));
        }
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

            var count = scope._count;
            for (var i = 0; i < count; i++)
                if (seen.Add(scope.NameAt(i))) yield return (scope.NameAt(i), scope.ValueAt(i));
        }
    }

    /// <summary>What is bound in the scopes of a function call, nearest first, but not in the global or module scope around them.</summary>
    internal IEnumerable<(string Name, SExprBase Value)> Locals()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var scope = this; scope is { IsTop: false }; scope = scope.Parent)
        {
            if (scope._bindings is not null)
            {
                foreach (var (name, cell) in scope._bindings)
                    if (seen.Add(name)) yield return (name, cell.Value);
                continue;
            }

            for (var i = 0; i < scope._count; i++)
                if (seen.Add(scope.NameAt(i))) yield return (scope.NameAt(i), scope.ValueAt(i));
        }
    }

    /// <summary>The names of the record types known in this scope and those around it.</summary>
    public IEnumerable<string> TypeNames()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        for (var scope = this; scope is not null; scope = scope.Parent)
            if (scope._rare?.Types is { } types) all.UnionWith(types.Keys);
        return all;
    }

    /// <summary>Binds (or rebinds) a name in this scope.</summary>
    public void Define(string name, SExprBase value)
    {
        if (Refuses(name)) return;
        NoteBinding(FormRegistry.IdOf(name));
        lock (this) Bind(name, value);
    }

    /// <summary>
    /// <see cref="Define"/> for a symbol that <see cref="Evaluator.RequireBindable"/> has passed, which has noted the
    /// binding, so that define, which may run many times over, does not look the name up again.
    /// </summary>
    internal void DefineChecked(string name, SExprBase value)
    {
        if (Refuses(name)) return;
        lock (this) Bind(name, value);
    }

    /// <summary>
    /// Notes that a name is about to be bound in this scope or one inside it, which matters if it is a special form's.
    /// Given the name's number, which is 0 for a name of none.
    /// </summary>
    internal void NoteBinding(int form)
    {
        if (form > 0) Root.BoundForms.Add(form, IsTop);
    }

    // Only the outermost scope's is used.
    internal BoundForms BoundForms => LazyInitializer.EnsureInitialized(ref Extras.Forms);

    /// <summary>
    /// <see cref="Define"/> without the lock, for the arguments and other names a scope is made to hold. Only the
    /// thread that made the scope may use it, before anything else could be writing to it. Others may be reading.
    /// </summary>
    internal void Bind(string name, SExprBase value)
    {
        if (_bindings is { } bindings)
        {
            DefineInDictionary(bindings, name, value);
            return;
        }

        var index = IndexOf(name);
        if (index >= 0)
        {
            SetValueAt(index, value);
            return;
        }

        var count = _count;
        if (count == MaxLinear)
        {
            EnsureDictionary();
            DefineInDictionary(_bindings!, name, value);
            return;
        }

        if (count == 0)
        {
            (_name, _value) = (name, value);
            _count = 1;
            return;
        }

        if (_names is null) MoveToArrays();
        else if (count == _names.Length)
        {
            var size = count < 4 ? 4 : MaxLinear;
            Array.Resize(ref _names, size);
            Array.Resize(ref _values, size);
        }

        _names[count] = name;
        _values![count] = value;
        _count = count + 1;
    }

    [MemberNotNull(nameof(_names), nameof(_values))]
    private void MoveToArrays()
    {
        var values = new SExprBase[4];
        var names = new string[4];
        (names[0], values[0]) = (_name!, _value!);
        // The values are published first, for a reader that finds the array of names, or that finds the lone value gone.
        _values = values;
        _names = names;
        Volatile.Write(ref _value, null);
    }

    /// <summary>
    /// Gives a new scope all its names at once, if there are few enough to be held in arrays. The scope then owns
    /// <paramref name="values"/> and writes to it. It never writes to <paramref name="names"/>, which can be shared.
    /// </summary>
    internal bool TryHold(string[] names, SExprBase[] values)
    {
        if (names.Length is 0 or > MaxLinear) return false;
        _names = names;
        _values = values;
        _count = names.Length;
        return true;
    }

    private void DefineInDictionary(ConcurrentDictionary<string, Cell> bindings, string name, SExprBase value)
    {
        // A cell that another scope owns is only shared here, so defining the name makes a cell of this scope's own.
        if (bindings.TryGetValue(name, out var cell) && cell.Owner == this) (cell.Value, cell.Declared) = (value, null);
        else bindings[name] = new Cell(this, value);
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
                if (scope.IsTop)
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
                value = scope.ValueAt(index);
                return true;
            }
        }

        if (Evaluator.IsOriginal(symbol.Name) && Original(symbol.Name) is { } original)
        {
            symbol.GlobalCell = original;
            value = original.Value;
            return true;
        }

        return TryLookupQualifiedType(symbol.Name, out value);
    }

    // lisp/name is the outermost scope's name, which is the language's own, whatever is bound inside it.
    private Cell? Original(string name)
    {
        var root = Root;
        return root._bindings?.GetValueOrDefault(Evaluator.Unprefixed(name));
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
                value = scope.ValueAt(index);
                return true;
            }
        }

        if (Evaluator.IsOriginal(name) && Original(name) is { } original)
        {
            value = original.Value;
            return true;
        }

        return TryLookupQualifiedType(name, out value);
    }

    /// <summary>
    /// Gives a new value to the nearest binding of a name, in this scope or one around it. False if there is none. A
    /// program that assigns a name only the language has gets one of its own, as if it had defined it.
    /// </summary>
    internal bool Assign(string name, SExprBase value)
    {
        Environment? program = null;
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope.IsProgramTop) program = scope;
            lock (scope)
            {
                if (scope._bindings is not null)
                {
                    if (!scope._bindings.TryGetValue(name, out var cell)) continue;
                    if (scope.Parent is null && program is not null) program.Define(name, value);
                    else if (!scope.Refuses(name, Taking.Change)) cell.Value = value;
                    return true;
                }

                var index = scope.IndexOf(name);
                if (index < 0) continue;
                scope.SetValueAt(index, value);
                return true;
            }
        }

        return false;
    }

    /// <summary>Records the declared type of a name just defined in this scope, or that it now has none.</summary>
    internal void Declare(string name, DeclaredParameter? declared)
    {
        // A parameter defined again has to be marked, or the function's declaration of it would still hold.
        if (declared is null && Closure?.Parameters.Contains(name) != true) return;
        if (OwnCell(name) is { } cell) cell.Declared = declared ?? new DeclaredParameter(name, TypeExpr.Any, "Any", default);
    }

    /// <summary>
    /// The declared type of the binding that <c>set!</c> of a name would change, with the scope its tests run in, or
    /// null if it has none. A rest parameter's type is of its items, so it is given none.
    /// </summary>
    internal (DeclaredParameter Declared, Environment Scope)? DeclaredOf(string name)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            var cell = scope._bindings?.GetValueOrDefault(name);
            if (cell?.Declared is { } defined) return (defined, cell.Owner);
            if (scope.Closure is { } closure && (closure.Types is not null || closure.Assigned is not null)
                && closure.Parameters.IndexOf(name) is >= 0 and var at)
            {
                if (closure.IsVariadic && at == closure.Required + closure.OptionalCount) return null;
                if (closure.Types is not { } types) return closure.Assigned!(at);
                return types.Each[at] is { } declared ? (declared, types.Scope) : null;
            }
            if (cell is not null || scope._bindings is null && scope.IndexOf(name) >= 0) return null;
        }

        return null;
    }

    /// <summary>
    /// What a function declares of a name, where the name is its parameter here rather than something bound inside it.
    /// </summary>
    internal TypeExpr? DeclaredParameterType(string name)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope.Closure is { } closure && closure.Parameters.IndexOf(name) is >= 0 and var at)
                // A rest parameter's type is that of each of its items.
                return closure.IsVariadic && at == closure.Required + closure.OptionalCount
                    ? null
                    : closure.Types?.Each[at]?.Type;
            if (scope._bindings?.ContainsKey(name) == true || scope._bindings is null && scope.IndexOf(name) >= 0)
                return null;
        }

        return null;
    }

    private string NameAt(int index) => _names is { } names ? names[index] : _name!;

    // A lone value that is gone by the time it is read has moved to the array.
    private SExprBase ValueAt(int index) =>
        _values is { } values ? values[index] : Volatile.Read(ref _value) ?? _values![index];

    private void SetValueAt(int index, SExprBase value)
    {
        if (_values is { } values) values[index] = value;
        else _value = value;
    }

    private int IndexOf(string name)
    {
        var count = _count; // before the names and values, which are then at least as new as it
        var names = _names;
        if (names is null) return count == 1 && ((object?)_name == name || _name == name) ? 0 : -1;
        for (var i = 0; i < count; i++)
        {
            var candidate = names![i];
            if ((object)candidate == name || candidate == name) return i;
        }

        return -1;
    }
}
