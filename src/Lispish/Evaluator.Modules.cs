using P = Lispish.CoreFormParts;

namespace Lispish;

public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> ModuleForms => new()
    {
        ["require"] = new("(require \"path\" [:as alias] [:refer (name...)] [:reload true] [:rename ((name other)...)])", "Evaluates a file the first time it is asked for. For a module, :as lets alias/name be written for each export, and :refer lets the names themselves be written. A name that starts lispish., such as lispish.frames, is a module that ships with Lispish.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalRequire(form, context.KernelScope)), CheckNames = static form => CheckRequireNames(form), Example = "(require \"shapes.lsp\" :as shapes)", Parts = [P.NameOrValue("path"), P.Option(":as"), P.Option(":refer"), P.Option(":rename"), P.Value("[option...]")], Arity = new(1, int.MaxValue, "path"), Waiting = Waiting.Require, MayWait = true },
        ["module"] = new("(module name (export name...))", "The first form of a file that is a module. What it exports is what it has defined by the end of the file.") { Evaluate = static (_, form) => throw ModuleNotFirst(form), Parts = [FormPart.Data("name"), FormPart.Data("[export...]") with { IsBody = true }], Arity = new(1, int.MaxValue, "name") },
        ["needs"] = new("(needs name...)", "The first form of a file of the core library: the files it uses, which are loaded before it.") { Evaluate = static (_, form) => throw NeedsNotFirst(form), Parts = [FormPart.Data("[name...]")], Arity = Arity.Unchecked }
    };

    private sealed record ModuleHeader(string Name, IReadOnlyList<Symbol> Exports);

    // (module name (export name...)), the first form of a file that is a module.
    private ModuleHeader ReadModuleHeader(List form, string path)
    {
        const string usage = "module expects (module name (export name...))";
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

    // A file's own module and needs are read as it is loaded, so one that is run is anywhere else: further down, inside
    // another form, typed, or evaluated from a string. What is said has to hold for each.
    private static EvalException ModuleNotFirst(List form) =>
        new("module must be the first form of a file", form.Position)
        {
            Details = new Diagnostic("Module out of place")
            {
                Primary = new Label(default, "this is not the first form of a file"),
                Text = "module must be the first form of a file.",
                Hint = "Write (module ...) as the first form of its file, outside any other form, and load the file with require."
            }
        };

    private static EvalException NeedsNotFirst(List form) =>
        new("needs must be the first form of a file of the core library", form.Position)
        {
            Details = new Diagnostic("Only for the core library")
            {
                Primary = new Label(default, "only the core library's own files are loaded by what they need"),
                Text = "needs must be the first form of a file of the core library.",
                Hint = "To use another file, write (require \"file.lsp\") instead."
            }
        };

    // (require "path" [:as alias] [:refer (name...)] [:reload true] [:rename ((name other)...)]) evaluates a file the first time it
    // is asked for. A name may be written for the file, and lispish.x is the library x (see Libraries). If the file is a module, :as lets alias/name be written for each name it exports, and :refer
    // lets the names themselves be written.
    private SExprBase EvalRequire(List form, Environment env)
    {
        var require = ReadRequire(form, env);
        return Import(require, RequireFile(require.File, form.Position), form, env);
    }

    private async ValueTask<SExprBase> RequireAsync(List form, Environment env)
    {
        var require = ReadRequire(form, env);
        return Import(require, await Carry(RequireFileAsync(require.File, form.Position)), form, env);
    }

    private sealed record Require(string File, string Written, Symbol? Alias,
        System.Collections.Generic.List<Symbol> Refer, Dictionary<string, Symbol> Rename, bool Reload);

    private const string RequireUsage =
        "require expects (require \"path\" [:as alias] [:refer (name...)] [:reload true] [:rename ((name other)...)])";

    // For an async function, which evaluates what follows an option before the form is run.
    private static void CheckRequireNames(List form)
    {
        for (var i = 2; i < form.Count; i += 2)
            if (form[i] is not KeywordValue { Name: "reload" or "as" or "refer" or "rename" })
                throw Misshapen(RequireUsage, form, form[i], "require has no such option here");
    }

    private Require ReadRequire(List form, Environment env)
    {
        // A module's name stands for its file, so (require acme.strings) is acme/strings.lsp.
        var requested = form.Count < 2 ? null : form[1] is Symbol { Package: null } named ? new StringValue(named.Name.Replace('.', '/') + ".lsp") : Eval(form[1], env);
        if (requested is not StringValue path || form.Count % 2 != 0)
            throw Misshapen(RequireUsage, form);
        var byName = form[1] is Symbol;
        var reload = false;

        Symbol? alias = null;
        var refer = new System.Collections.Generic.List<Symbol>();
        var rename = new Dictionary<string, Symbol>(StringComparer.Ordinal);
        for (var i = 2; i < form.Count; i += 2)
        {
            switch (form[i], form[i + 1])
            {
                case (KeywordValue { Name: "reload" }, var flag):
                    reload = IsTruthy(Eval(flag, env));
                    break;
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
                    throw Misshapen(RequireUsage, form, form[i], "require has no such option here");
            }
        }

        var builtIn = form[1] is Symbol { Package: null } symbol && Libraries.IsReserved(symbol.Name) ? symbol.Name : null;
        var full = builtIn is null ? FileToRequire(path.Value, byName, form.Position) : BuiltInToRequire(builtIn, form.Position);
        if (reload) Forget(full);
        return new Require(full, builtIn ?? path.Value, alias, refer, rename, reload);
    }

    // A library is only ever the one in the assembly, so that no file can stand in for it.
    private static string BuiltInToRequire(string name, SourcePosition at) =>
        Libraries.PathOf(name) ?? throw new EvalException(
            $"require: there is no built-in module {name}; the built-in modules are {string.Join(", ", Libraries.Names)}", at);

    private static string FileToRequire(string path, bool byName, SourcePosition at)
    {
        if (FindFile(path, byName, FolderOf(at)) is { } found) return found;

        var full = Path.GetFullPath(path, FolderOf(at));
        var missing = byName ? $"no module file {path} (looked in {Path.GetDirectoryName(full)})" : $"file not found: {full}";
        if (Libraries.MeantBy(path) is { } meant)
            throw new EvalException($"require: {missing}; for the built-in module, write (require {meant})", at);
        return byName ? throw new EvalException($"require: {missing}", at) : full;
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

    // Gives the names that were asked for, from the module that was required.
    private static SExprBase Import(Require require, Module? module, List form, Environment env)
    {
        var (_, written, alias, refer, rename, reload) = require;
        if (alias is null && refer.Count == 0 && rename.Count == 0) return NilValue.Instance;
        if (module is null) throw new EvalException($"require: {written} is not a module", form.Position);

        var unknown = rename.Keys.FirstOrDefault(n => refer.All(r => r.Name != n));
        if (unknown is not null)
            throw new EvalException($"require: {unknown} is renamed but not referred", form.Position);

        if (alias is not null)
        {
            foreach (var (name, cell) in module.Exports) LinkName(env, $"{alias.Name}/{name}", cell, form.Position, reload);
            foreach (var (name, type) in module.Types) LinkType(env, $"{alias.Name}/{name}", type, form.Position, reload);
            env.DefineModuleAlias(alias.Name, module);
        }

        foreach (var name in refer)
        {
            var target = rename.TryGetValue(name.Name, out var other) ? other.Name : name.Name;
            if (module.Exports.TryGetValue(name.Name, out var cell)) LinkName(env, target, cell, name.Position, reload);
            else if (module.Types.TryGetValue(name.Name, out var type)) LinkType(env, target, type, name.Position, reload);
            else throw NotExported(module, name);
        }

        return NilValue.Instance;
    }

    private static EvalException NotExported(Module module, Symbol name) =>
        new($"require: {module.Name} does not export {name.Name}", name.Position)
        {
            Explain = at => NotExportedBy(module, name.Name, "", at)
        };

    // Names are linked, not copied, so a module that changes what a name is bound to is seen by what requires it.
    private static void LinkName(Environment env, string name, Cell cell, SourcePosition at, bool replace)
    {
        if (env.OwnCell(name) is { } existing && existing != cell && !replace)
            throw new EvalException($"require: {name} is already defined", at);
        env.Link(name, cell);
    }

    private static void LinkType(Environment env, string name, string type, SourcePosition at, bool replace)
    {
        if (env.TryGetOwnAlias(name, out var existing) && existing != type && !replace)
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

    /// <summary>Whether a name means something where the REPL's input is evaluated.</summary>
    internal bool IsDefined(string name) => (_replScope ?? _global).TryLookup(name, out _);

    // Makes a file as if it had not been required, so that requiring it evaluates it again.
    private void Forget(string path)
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
