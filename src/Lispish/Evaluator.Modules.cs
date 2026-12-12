namespace Lispish;

public sealed partial class Evaluator
{
    private sealed record ModuleHeader(string Name, IReadOnlyList<Symbol> Exports);

    // (module name (export name...)), the first form of a file that is a module.
    private ModuleHeader ReadModuleHeader(List form, string path)
    {
        const string usage = "module expects (module name (export name...))";
        if (form.Count is < 2 or > 3 || form[1] is not Symbol { Package: null } name) throw new EvalException(usage, form.Position);

        var exports = new System.Collections.Generic.List<Symbol>();
        if (form.Count == 3)
        {
            if (form[2] is not List { IsEmpty: false, First: Symbol { Package: null, Name: "export" } } list)
                throw new EvalException(usage, form.Position);
            foreach (var item in list.Rest)
                exports.Add(item as Symbol is { Package: null } symbol
                    ? symbol
                    : throw new EvalException($"module: cannot export {item.ToSyntax()}", item.Position));
        }

        lock (_gate)
        {
            if (_moduleNames.TryGetValue(name.Name, out var other) && other != path)
                throw new EvalException($"module {name.Name} is already declared by {other}", name.Position);
            _moduleNames[name.Name] = path;
        }

        return new ModuleHeader(name.Name, exports);
    }

    // What a module exports is what it has defined by the end of its file, so it may be defined in any order.
    private static Module MakeModule(ModuleHeader header, string path, Environment scope)
    {
        var exports = new Dictionary<string, Cell>(StringComparer.Ordinal);
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in header.Exports)
        {
            if (scope.OwnCell(name.Name) is { } cell) exports[name.Name] = cell;
            else if (scope.TryGetOwnAlias(name.Name, out var type)) types[name.Name] = type;
            else throw new EvalException($"module {header.Name} exports {name.Name}, which it does not define", name.Position);
        }

        return new Module(header.Name, path, scope, exports, types);
    }

    // (require "path" [:as alias] [:refer (name...)] [:rename ((name other)...)]) evaluates a file the first time it
    // is asked for. If the file is a module, :as lets alias/name be written for each name it exports, and :refer
    // lets the names themselves be written.
    private SExprBase EvalRequire(List form, Environment env)
    {
        const string usage = "require expects (require \"path\" [:as alias] [:refer (name...)] [:rename ((name other)...)])";
        if (form.Count < 2 || Eval(form[1], env) is not StringValue path || form.Count % 2 != 0)
            throw new EvalException(usage, form.Position);

        Symbol? alias = null;
        var refer = new System.Collections.Generic.List<Symbol>();
        var rename = new Dictionary<string, Symbol>(StringComparer.Ordinal);
        for (var i = 2; i < form.Count; i += 2)
        {
            switch (form[i], form[i + 1])
            {
                case (KeywordValue { Name: "as" }, Symbol { Package: null } name):
                    alias = name;
                    break;
                case (KeywordValue { Name: "refer" }, List names) when names.All(n => n is Symbol { Package: null }):
                    refer.AddRange(names.Cast<Symbol>());
                    break;
                case (KeywordValue { Name: "rename" }, List pairs)
                    when pairs.All(p => p is List { Count: 2 } pair && pair[0] is Symbol { Package: null } && pair[1] is Symbol { Package: null }):
                    foreach (List pair in pairs) rename[((Symbol)pair[0]).Name] = (Symbol)pair[1];
                    break;
                default:
                    throw new EvalException(usage, form[i].Position);
            }
        }

        var full = Path.GetFullPath(path.Value, FolderOf(form.Position));
        var module = RequireFile(full, form.Position);
        if (alias is null && refer.Count == 0 && rename.Count == 0) return NilValue.Instance;
        if (module is null) throw new EvalException($"require: {path.Value} is not a module", form.Position);

        var unknown = rename.Keys.FirstOrDefault(n => refer.All(r => r.Name != n));
        if (unknown is not null)
            throw new EvalException($"require: {unknown} is renamed but not referred", form.Position);

        if (alias is not null)
        {
            foreach (var (name, cell) in module.Exports) LinkName(env, $"{alias.Name}/{name}", cell, form.Position);
            foreach (var (name, type) in module.Types) LinkType(env, $"{alias.Name}/{name}", type, form.Position);
            env.DefineModuleAlias(alias.Name, module);
        }

        foreach (var name in refer)
        {
            var target = rename.TryGetValue(name.Name, out var other) ? other.Name : name.Name;
            if (module.Exports.TryGetValue(name.Name, out var cell)) LinkName(env, target, cell, name.Position);
            else if (module.Types.TryGetValue(name.Name, out var type)) LinkType(env, target, type, name.Position);
            else throw new EvalException($"require: {module.Name} does not export {name.Name}", name.Position);
        }

        return NilValue.Instance;
    }

    // Names are linked, not copied, so a module that changes what a name is bound to is seen by what requires it.
    private static void LinkName(Environment env, string name, Cell cell, SourcePosition at)
    {
        if (env.OwnCell(name) is { } existing && existing != cell)
            throw new EvalException($"require: {name} is already defined", at);
        env.Link(name, cell);
    }

    private static void LinkType(Environment env, string name, string type, SourcePosition at)
    {
        if (env.TryGetOwnAlias(name, out var existing) && existing != type)
            throw new EvalException($"require: {name} is already defined", at);
        env.DefineAlias(name, type);
    }

    // For a name written as alias/name, which is either not one a module has been given, or not one it exports.
    private static string UnboundMessage(Symbol symbol, Environment env)
    {
        var slash = symbol.Name.IndexOf('/');
        return slash > 0 && env.TryLookupModuleAlias(symbol.Name[..slash], out var module)
            ? $"{symbol.Name}: {module.Name} does not export {symbol.Name[(slash + 1)..]}"
            : $"Unbound symbol: {symbol.Name}";
    }

    // (modules) lists, in order, the names of the modules that have been loaded.
    private List EvalModules(List list)
    {
        if (list.Count != 1) throw new EvalException("modules expects (modules)", list.Position);
        lock (_gate) return new List([.. _moduleNames.Keys.Order(StringComparer.Ordinal).Select(n => (SExprBase)new StringValue(n))]);
    }

    /// <summary>What the module reached through an alias at the top level exports, for completion.</summary>
    internal IEnumerable<string> ExportsOfAlias(string alias) =>
        _global.TryLookupModuleAlias(alias, out var module)
            ? module.Exports.Keys.Concat(module.Types.Keys)
            : [];

    // Where the REPL's input is evaluated, if it has entered a module instead of working at the top level.
    private Environment? _replScope;

    /// <summary>Evaluates what follows inside a loaded module, as if typed in its file. Without a name, goes back out.</summary>
    public void EnterModule(string? name)
    {
        if (name is null) { _replScope = null; return; }
        Module? found;
        lock (_gate) found = _required.Values.FirstOrDefault(r => r.Module?.Name == name)?.Module;
        _replScope = (found ?? throw new EvalException($"in-module: no module named {name} has been loaded", default)).Scope;
    }
}
