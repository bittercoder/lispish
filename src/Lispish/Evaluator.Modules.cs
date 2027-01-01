namespace Lispish;

public sealed partial class Evaluator
{
    private sealed record ModuleHeader(string Name, IReadOnlyList<Symbol> Exports, SourcePosition At)
    {
        public List? Meta { get; init; }
    }

    // (module name (export name...)), the first form of a file that is a module.
    private ModuleHeader ReadModuleHeader(List form, string path)
    {
        const string usage = "module expects (module name (export name...))";
        var (bare, meta) = MetaClause.Take(form, 2);
        form = bare;
        if (form.Count is < 2 or > 3 || form[1] is not Symbol { Package: null } name) throw Misshapen(usage, form);

        var exports = new System.Collections.Generic.List<Symbol>();
        if (form.Count == 3)
        {
            if (form[2] is not List { IsEmpty: false, First: Symbol { Package: null, Name: "export" } } list)
                throw Misshapen(usage, form);
            foreach (var item in list.Rest)
                exports.Add(item as Symbol is { Package: null } symbol
                    ? symbol
                    : throw new EvalException($"module: cannot export {item.ToSyntax()}", item.Position));
        }

        if (Libraries.IsReserved(name.Name) && !Libraries.IsLibrary(path))
            throw new EvalException(
                $"module {name.Name}: names that start lispish. are reserved for the modules that ship with Lispish", name.Position);

        // A package's names are its own, apart from the program's and from other packages'.
        var key = (PackagePath.Is(path) ? PackagePath.Split(path).Id : "", name.Name);
        lock (_gate)
        {
            if (_moduleNames.TryGetValue(key, out var other) && other != path)
                throw new EvalException($"module {name.Name} is already declared by {other}", name.Position);
            _moduleNames[key] = path;
        }

        return new ModuleHeader(name.Name, exports, name.Position) { Meta = meta };
    }

    // What a module exports is what it has defined by the end of its file, so it may be defined in any order.
    private Module MakeModule(ModuleHeader header, string path, Environment scope)
    {
        var exports = new Dictionary<string, Cell>(StringComparer.Ordinal);
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        var declarations = new Dictionary<string, TypeDef>(StringComparer.Ordinal);
        var records = new Dictionary<string, RecordType>(StringComparer.Ordinal);
        foreach (var name in header.Exports)
        {
            if (scope.OwnDeclaration(name.Name) is { } declaration) declarations[name.Name] = declaration;
            if (scope.OwnType(name.Name) is { } record) records[name.Name] = record;
            if (IsPrivate(scope, name.Name))
                throw MetaProblem($"module {header.Name} exports {name.Name}, which is private", name.Position,
                    "Private definition", "its (:meta (private)) keeps it in the module", "Take it out of the export list, or remove (private).");
            if (IsPrivateShape(name.Name) && scope.OwnCell(name.Name) is { Value: TypeAliasValue })
                throw MetaProblem($"module {header.Name} exports {name.Name}, which is private", name.Position,
                    "Private definition", "the % keeps this type in the module", "Take it out of the export list, or name it without the %.");
            if (scope.OwnCell(name.Name) is { } cell) exports[name.Name] = cell;
            else if (scope.TryGetOwnAlias(name.Name, out var type)) types[name.Name] = type;
            else if (!declarations.ContainsKey(name.Name))
                throw new EvalException($"module {header.Name} exports {name.Name}, which it does not define", name.Position);
        }

        ReadModuleMeta(header.Name, header.Meta, scope);
        var module = new Module(header.Name, path, scope, exports, types);
        foreach (var (name, declaration) in declarations) module.Declarations[name] = declaration;
        foreach (var (name, record) in records) module.Records[name] = record;
        return module;
    }

    /// <summary>
    /// The file that require or load asks for, from a file in a folder, or null if there is none. A require by name looks
    /// beside the file that asks, then in each folder above it, then in the folder the program was started in.
    /// </summary>
    internal static string? FindFile(string path, bool byName, string folder)
    {
        var full = Path.GetFullPath(path, folder);
        return File.Exists(full) ? full : byName ? FindInFolders(path, folder) : null;
    }

    // For a name written as alias/name, which is either not one a module has been given, or not one it exports.
    private static string UnboundMessage(Symbol symbol, Environment env)
    {
        var slash = symbol.Name.IndexOf('/');
        return slash > 0 && env.TryLookupModuleAlias(symbol.Name[..slash], out var module)
            ? $"{symbol.Name}: {module.Name} does not export {symbol.Name[(slash + 1)..]}"
            : $"Unbound symbol: {symbol.Name}";
    }

    /// <summary>The names of the modules that have been loaded, in order.</summary>
    internal string[] LoadedModuleNames()
    {
        lock (_gate) return [.. _moduleNames.Keys.Select(k => k.Name).Distinct().Order(StringComparer.Ordinal)];
    }

    /// <summary>What the module reached through an alias at the top level exports, for completion.</summary>
    internal IEnumerable<string> ExportsOfAlias(string alias) =>
        _global.TryLookupModuleAlias(alias, out var module)
            ? module.ExportedNames
            : [];

    // Where the REPL's input is evaluated, if it has entered a module instead of working at the top level.
    private Environment? _replScope;

    /// <summary>Evaluates what follows inside a loaded module, as if typed in its file. Without a name, goes back out.</summary>
    public void EnterModule(string? name)
    {
        if (name is null) { _replScope = null; return; }
        Module? found;
        // The program's own module of a name comes before a package's.
        lock (_gate)
            found = _required.Values.Select(r => r.Module).Where(m => m?.Name == name)
                .OrderBy(m => PackagePath.Is(m!.Path)).FirstOrDefault();
        _replScope = (found ?? throw new EvalException($"in-module: no module named {name} has been loaded", default)).Scope;
    }

    /// <summary>Whether a name means something where the REPL's input is evaluated.</summary>
    internal bool IsDefined(string name) => (_replScope ?? _global).TryLookup(name, out _);

    // Makes a file as if it had not been required, so that requiring it evaluates it again.
    internal void Forget(string path)
    {
        lock (_gate)
        {
            if (_required.TryGetValue(path, out var existing) && !existing.Done) return;
            _required.Remove(path);
            foreach (var name in _moduleNames.Where(n => n.Value == path).Select(n => n.Key).ToList())
                _moduleNames.Remove(name);
        }
    }

    private static string? FindInFolders(string relative, string folder)
    {
        for (var dir = folder; dir is not null; dir = Path.GetDirectoryName(dir))
            if (Path.Combine(dir, relative) is var candidate && File.Exists(candidate)) return candidate;
        var fromRoot = Path.GetFullPath(relative);
        return File.Exists(fromRoot) ? fromRoot : null;
    }
}
