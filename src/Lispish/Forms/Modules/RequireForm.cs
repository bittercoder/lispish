using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (require "path" [:as alias] [:refer (name...)] [:reload true] [:rename ((name other)...)]) evaluates a file the first
/// time it is asked for. A name may be written for the file, and lispish.x is the library x (see Libraries). If the file is
/// a module, :as lets alias/name be written for each name it exports, and :refer lets the names themselves be written.
/// </summary>
internal sealed class RequireForm() : WaitingForm("require")
{
    protected override Evaluator.SpecialForm Describe() => new("(require \"path\" [:as alias] [:refer (name...)] [:reload true] [:rename ((name other)...)])", "Evaluates a file the first time it is asked for. For a module, :as lets alias/name be written for each export, :refer lets the names themselves be written, and module/Type always names a type it exports. A name that starts lispish., such as lispish.frames, is a module that ships with Lispish.")
    {
        Check = static (_, form) => Check(form),
                Example = "(require \"shapes.lsp\" :as shapes)",
        Parts = [P.NameOrValue("path"), P.Option(":as"), P.Option(":refer"), P.Option(":rename"), P.Value("[option...]")],
        Arity = new(1, int.MaxValue, "path"),
        MayWait = true
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        var require = Read(evaluator, form, env);
        return Step.Value(Import(require, evaluator.RequireFile(require.File, form.Position), form, env));
    }

    // What follows an option is waited for before the form is read, and then the file is loaded.
    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        return Wait.Values(form, env);
    }

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        if (progress.State is Pending pending)
            return Wait.Value(Import(pending.Require, pending.Module.Result, pending.Form, env));

        var written = (List)value;
        var require = Read(evaluator, written, env);
        var module = evaluator.RequireFileAsync(require.File, written.Position).AsTask();
        progress.State = new Pending(require, written, module);
        return Wait.Until(module);
    }

    private sealed record Pending(Require Require, List Form, Task<Module?> Module);

    private sealed record Require(string File, string Written, Symbol? Alias,
        System.Collections.Generic.List<Symbol> Refer, Dictionary<string, Symbol> Rename, bool Reload);

    private const string RequireUsage =
        "require expects (require \"path\" [:as alias] [:refer (name...)] [:reload true] [:rename ((name other)...)])";

    // There is a path, and after it an option and its value each time. A path that is neither a name nor a string is
    // only known once it is evaluated, but for one that is written as itself.
    private static void Check(List form)
    {
        if (form.Count < 2) throw Evaluator.Misshapen(RequireUsage, form);
        CheckNames(form);
        if (form.Count % 2 != 0 || form[1] is not (Symbol or List { IsEmpty: false } or StringValue))
            throw Evaluator.Misshapen(RequireUsage, form);
        CheckVectors(form);
    }

    // [a b] is how Clojure writes the names, and here they are written in parentheses.
    private static void CheckVectors(List form)
    {
        for (var i = 2; i + 1 < form.Count; i += 2)
        {
            if (form[i] is not KeywordValue { Name: "refer" or "rename" } option) continue;
            var wrong = form[i + 1];
            var renames = option.Name == "rename";
            if (wrong is not VectorValue && !(renames && wrong is List pairs && pairs.Any(p => p is VectorValue))) continue;

            var items = BindingList.Items(wrong)!;
            var written = renames
                ? new List([.. items.Select(p => p is VectorValue pair ? new List([.. BindingList.Items(pair)!]) : p)])
                : new List([.. items]);
            var shape = renames ? "((name other)...)" : "(name...)";
            var message = $"require: :{option.Name} takes {shape} in parentheses, not in [ ]";
            throw new EvalException(message, wrong.Position)
            {
                Explain = at => new Diagnostic("Wrong part")
                {
                    Primary = new Label(default, $"write these in parentheses after :{option.Name}"),
                    Hint = $"Write :{option.Name} {written.ToSyntax()}.",
                    Fixes = FixEdits.Rewrite(at, wrong, written, "Write it in parentheses", Confidence.Certain) is { } fix
                        ? [fix]
                        : []
                }
            };
        }
    }

    // For an async function, which evaluates what follows an option before the form is run.
    private static void CheckNames(List form)
    {
        for (var i = 2; i < form.Count; i += 2)
            if (form[i] is not KeywordValue { Name: "reload" or "as" or "refer" or "rename" })
                throw Evaluator.Misshapen(RequireUsage, form, form[i], "require has no such option here");
    }

    private static Require Read(Evaluator evaluator, List form, Environment env)
    {
        // A module's name stands for its file, so (require acme.strings) is acme/strings.lsp.
        var requested = form[1] is Symbol { Package: null } named ? new StringValue(ModuleNames.ToFile(named.Name)) : evaluator.Eval(form[1], env);
        if (requested is not StringValue path) throw Evaluator.Misshapen(RequireUsage, form);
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
                    reload = Evaluator.Condition(evaluator.Eval(flag, env), flag, form);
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
                    throw Evaluator.Misshapen(RequireUsage, form, form[i], "require has no such option here");
            }
        }

        var builtIn = form[1] is Symbol { Package: null } symbol && Libraries.IsReserved(symbol.Name) ? symbol.Name : null;
        var full = builtIn is not null ? BuiltInToRequire(builtIn, form.Position)
            : FileToRequire(evaluator, path.Value, byName, FolderFor(form), form.Position);
        if (reload) evaluator.Forget(full);
        return new Require(full, builtIn ?? path.Value, alias, refer, rename, reload);
    }

    // A library is only ever the one in the assembly, so that no file can stand in for it.
    private static string BuiltInToRequire(string name, SourcePosition at) =>
        Libraries.PathOf(name) ?? throw new EvalException(
            $"require: there is no built-in module {name}; the built-in modules are {string.Join(", ", Libraries.Names)}", at);

    // Where a require looks from. A name that a package's template holds means what it means in the package, wherever
    // the macro is called; what a caller gave the macro has no such home.
    private static string FolderFor(List form) =>
        form[1] is Symbol { Home.PackageFile: { } file } ? Evaluator.DirectoryOf(file)
        : Evaluator.FolderOf(form.Position);

    private static string FileToRequire(
        Evaluator evaluator, string path, bool byName, string folder, SourcePosition at)
    {
        var module = byName ? ModuleNames.OfFile(path) : null;
        if (PackagePath.Is(path))
            return evaluator.HasPackageFile(path, folder)
                ? path
                : throw NotInReferencedPackage(path, at);
        if (PackagePath.Is(folder)) return InPackage(evaluator, path, module, folder, at);
        if (Evaluator.FindFile(path, byName, folder) is { } found) return found;
        if (module is not null)
        {
            if (evaluator.PackageModule(module, null) is { } packaged) return packaged;
            if (evaluator.UnlistedPackageOf(module) is { } unlisted)
                throw new EvalException(
                    $"require: {module} is in the package {unlisted.Id}, which the project does not list", at)
                {
                    Explain = where => new Diagnostic("Package not listed")
                    {
                        Primary = new Label(where, $"{unlisted.Id} is here only for a package that depends on it"),
                        Hint = $"List it too: (\"{unlisted.Id}\" \"{unlisted.Version}\") in :packages of {Project.FileName}."
                    }
                };
        }

        var full = Path.GetFullPath(path, folder);
        var missing = byName ? $"no module file {path} (looked in {Path.GetDirectoryName(full)})" : $"file not found: {full}";
        if (Libraries.MeantBy(path) is { } meant)
            throw new EvalException($"require: {missing}; for the built-in module, write (require {meant})", at);
        return byName ? throw new EvalException($"require: {missing}", at) : full;
    }

    // A package's path is what a macro of a package writes, and it reaches only what the code that runs it may.
    private static EvalException NotInReferencedPackage(string path, SourcePosition at)
    {
        var (id, version, file) = PackagePath.Split(path);
        var reason = "no package that can be required from here has this file";
        return new EvalException($"require: {reason}: {path}", at)
        {
            Explain = where => new Diagnostic("File of another package")
            {
                Primary = new Label(where, $"{id} {version} is not listed, or has no {file}"),
                Hint = $"Require the module by its name, and list its package in :packages of {Project.FileName}."
            }
        };
    }

    // What a file of a package requires is in that package or in what it depends on, and never on disk.
    private static string InPackage(Evaluator evaluator, string path, string? module, string folder, SourcePosition at)
    {
        if (module is not null)
        {
            if (evaluator.PackageModule(module, folder) is { } packaged) return packaged;
        }
        else if (PackagePath.Combine(folder, path) is { } file && PackagePath.Read(file) is not null)
        {
            return file;
        }

        var package = PackagePath.Split(folder).Id;
        var (title, reason, hint) = module is null
            ? ("File not in the package", $"the package {package} has no file {path}",
                $"Ask the author of {package} to embed the file, or to correct the path.")
            : ("Module not in the package", $"neither the package {package} nor one it depends on has {module}",
                $"Ask the author of {package} to embed it, or to depend on the package that has it.");
        throw new EvalException($"require: {reason}", at)
        {
            Explain = where => new Diagnostic(title) { Primary = new Label(where, reason), Hint = hint }
        };
    }

    // Gives the names that were asked for, from the module that was required.
    private static SExprBase Import(Require require, Module? module, List form, Environment env)
    {
        var (_, written, alias, refer, rename, reload) = require;
        if (module is not null) env.DefineRequired(module);
        if (alias is null && refer.Count == 0 && rename.Count == 0) return NilValue.Instance;
        if (module is null) throw new EvalException($"require: {written} is not a module", form.Position);

        var unknown = rename.Keys.FirstOrDefault(n => refer.All(r => r.Name != n));
        if (unknown is not null)
            throw new EvalException($"require: {unknown} is renamed but not referred", form.Position);

        if (alias is { Name: "lisp" })
            throw new EvalException("require: lisp cannot be an alias, as lisp/name is the built-in name", alias.Position)
            {
                Explain = _ => new Diagnostic("Reserved alias")
                {
                    Primary = new Label(default, "lisp/ is how the built-in names are written"),
                    Hint = "Choose another alias, such as :as lib."
                }
            };

        if (alias is not null)
        {
            foreach (var (name, cell) in module.Exports) LinkName(env, $"{alias.Name}/{name}", cell, form.Position, reload);
            foreach (var (name, type) in module.Types) LinkType(env, $"{alias.Name}/{name}", type, form.Position, reload);
            foreach (var (name, declaration) in module.Declarations) env.DefineDeclaration($"{alias.Name}/{name}", declaration);
            foreach (var (name, record) in module.Records) env.DefineType($"{alias.Name}/{name}", record);
            env.DefineModuleAlias(alias.Name, module);
        }

        foreach (var name in refer)
        {
            var target = rename.TryGetValue(name.Name, out var other) ? other.Name : name.Name;
            var declared = module.Declarations.TryGetValue(name.Name, out var declaration);
            if (module.Exports.TryGetValue(name.Name, out var cell)) LinkName(env, target, cell, name.Position, reload);
            else if (module.Types.TryGetValue(name.Name, out var type)) LinkType(env, target, type, name.Position, reload);
            else if (!declared) throw NotExported(module, name);

            // Only once the name is linked, so that a require that fails takes no type's place.
            if (declared) env.DefineDeclaration(target, declaration!);
            if (module.Records.TryGetValue(name.Name, out var record)) env.DefineType(target, record);
        }

        return NilValue.Instance;
    }

    private static EvalException NotExported(Module module, Symbol name) =>
        new($"require: {module.Name} does not export {name.Name}", name.Position)
        {
            Explain = at => Evaluator.NotExportedBy(module, name.Name, "", at)
        };

    // Names are linked, not copied, so a module that changes what a name is bound to is seen by what requires it.
    private static void LinkName(Environment env, string name, Cell cell, SourcePosition at, bool replace)
    {
        Evaluator.RequireUnreserved(name, at);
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
}
