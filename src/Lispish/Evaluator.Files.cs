namespace Lispish;

public sealed partial class Evaluator
{
    // The files that require has evaluated or is evaluating, and what each evaluation is waiting for. The gate is not held
    // while a file is evaluated, as it may wait for another thread that requires something.
    private readonly object _gate = new();
    private readonly Dictionary<string, Requirement> _required = new(StringComparer.Ordinal);
    private readonly Dictionary<Loading, Requirement> _awaited = [];

    // The file that declared each module's name, so that two files cannot be the same module. Guarded by the gate.
    private readonly Dictionary<(string Package, string Name), string> _moduleNames = [];

    private sealed class Requirement
    {
        public Loading Owner { get; }
        // What waits must not carry on inside Release, on the thread that loaded the file.
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Done { get; set; }
        public Module? Module { get; set; }

        public Requirement()
        {
            Owner = Loader;
            Owner.Owns = true;
        }
    }

    // An evaluation that can load files. That of an async call has the one that called it as its caller, where that
    // one has loaded anything, as a file cannot wait for what was called while it was being loaded.
    private sealed class Loading(Loading? caller)
    {
        public Loading? Caller => caller;
        public bool Owns { get; set; }

        public static Loading CalledBy(Loading? caller) => new(caller is { Owns: true } ? caller : caller?.Caller);
    }

    // The file this thread is evaluating, for a path that is passed to load by code that has no file.
    [ThreadStatic] private static string? _evaluatingFile;

    // Which evaluation this thread is running, for telling a file that requires itself from one that two require. An
    // evaluation that awaits takes it with it to whichever thread it carries on on.
    [ThreadStatic] private static Loading? _loader;
    private static Loading Loader => _loader ??= new Loading(null);

    private BuiltinFunction _load = null!;

    // (load "path") evaluates a file and gives its last value. (require "path") evaluates it only if it has not been.
    private void DefineFiles()
    {
        _load = DefineFileFunction("load", (path, at) => Load(path, "load", at).Result,
            "Evaluates a file, each time it is asked for, and gives its last value. The path is from the folder of the file that asks.");
    }

    // Evaluates a file once, however often it is asked for. Gives the module it is, or null if it is not one.
    internal Module? RequireFile(string path, SourcePosition at)
    {
        Requirement mine;
        lock (_gate)
        {
            while (_required.TryGetValue(path, out var other))
            {
                if (other.Done) return other.Module;
                if (WaitsFor(other, Loader))
                    throw new EvalException($"require: circular reference to {path}", at);
                if (_mustNotWait)
                    throw new EvalException($"require: cannot wait here for {path}, which is still being loaded", at);

                // Another thread is evaluating it, so what it defines is not all there yet.
                _awaited[Loader] = other;
                Monitor.Wait(_gate);
                _awaited.Remove(Loader);
            }

            _required[path] = mine = new Requirement();
        }

        try
        {
            mine.Module = Load(path, "require", at).Module;
            mine.Done = true;
            return mine.Module;
        }
        finally
        {
            Release(path, mine);
        }
    }

    // RequireFile, where what is waited for is awaited.
    internal async ValueTask<Module?> RequireFileAsync(string path, SourcePosition at)
    {
        var loader = Loader;
        Requirement mine;
        while (true)
        {
            Requirement? other;
            lock (_gate)
            {
                if (!_required.TryGetValue(path, out other))
                {
                    _required[path] = mine = new Requirement();
                    break;
                }

                if (other.Done) return other.Module;
                if (WaitsFor(other, loader))
                    throw new EvalException($"require: circular reference to {path}", at);
                _awaited[loader] = other;
            }

            await Resuming(other.Finished.Task);
            lock (_gate) _awaited.Remove(loader);
        }

        try
        {
            mine.Module = (await Carry(LoadAsync(path, "require", at))).Module;
            mine.Done = true;
            return mine.Module;
        }
        finally
        {
            Release(path, mine);
        }
    }

    // Lets those waiting for a file know that it is finished with, and forgets it if it failed.
    private void Release(string path, Requirement mine)
    {
        lock (_gate)
        {
            if (!mine.Done)
            {
                _required.Remove(path);
                foreach (var name in _moduleNames.Where(n => n.Value == path).Select(n => n.Key).ToList())
                    _moduleNames.Remove(name);
            }

            Monitor.PulseAll(_gate);
        }

        mine.Finished.SetResult();
    }

    // Whether waiting for a requirement would be waiting for the evaluation itself, directly or through others.
    private bool WaitsFor(Requirement? requirement, Loading loader)
    {
        while (requirement is { Done: false })
        {
            for (var mine = loader; mine is not null; mine = mine.Caller)
                if (requirement.Owner == mine) return true;
            requirement = _awaited.GetValueOrDefault(requirement.Owner);
        }

        return false;
    }

    // A function of a path, which is relative to the folder of the file it is written in.
    private BuiltinFunction DefineFileFunction(string name, Func<string, SourcePosition, SExprBase> body, string doc)
    {
        var function = new BuiltinFunction(name, (args, at) => body(FileArgument(name, args, at), at))
            { Signature = "\"path\"", Doc = doc };
        _core.Define(name, function);
        return function;
    }

    private static string FileArgument(string name, IReadOnlyList<SExprBase> args, SourcePosition at) =>
        args is [StringValue path]
            ? FullPath(path.Value, FolderOf(at), at)
            : args is [var other] ? throw NotA(0, name, "a path, as a string", other)
            : throw EvalException.Misused($"{name} expects ({name} \"path\")");

    internal static string FolderOf(SourcePosition at) =>
        (at.File ?? _evaluatingFile) is { } file ? DirectoryOf(file) : Directory.GetCurrentDirectory();

    // Path would rewrite a package's path as Windows writes one.
    private static string DirectoryOf(string file) =>
        PackagePath.Is(file) ? file[..file.LastIndexOf('/')] : Path.GetDirectoryName(file)!;

    // A path written in a file, from the file's folder. A package's path is whole already, as one that a macro of a
    // package wrote is.
    private static string FullPath(string path, string folder, SourcePosition at) =>
        PackagePath.Is(path) ? path
        : !PackagePath.Is(folder) ? Path.GetFullPath(path, folder)
        : PackagePath.Combine(folder, path) ?? throw OutOfPackage(path, folder, at);

    // A library reads what is in its package, and nothing of the machine that it happens to run on.
    private static EvalException OutOfPackage(string path, string folder, SourcePosition at)
    {
        var package = PackagePath.Split(folder).Id;
        var reason = $"{path} leads out of the package {package}";
        return new EvalException(reason, at)
        {
            Explain = where => new Diagnostic("Path out of the package")
            {
                Primary = new Label(where, reason),
                Hint = $"Ask the author of {package} to embed the file, and to give its path inside the package."
            }
        };
    }

    // A template's code is placed where its macro is called, so a path written in a template is made whole while the
    // file it was written in is still known.
    // Only where load and require are still the functions that read files: a form is data where they are named otherwise.
    internal List ResolvePath(List form, SourcePosition written, bool literal, Environment env)
    {
        if (written.File is not { } file || form is not { Count: >= 2, First: Symbol { Package: null } head })
            return form;
        var packaged = PackagePath.Is(file);
        var require = Is(head, "require");
        // With options, only in a package, whose files the code that a macro is called in cannot name.
        if (!(require && (packaged || form.Count == 2))
            && !(form.Count == 2 && Is(head, "load")
                 && env.TryLookup(head.Name, out var bound) && bound is BuiltinFunction { Name: "load" }))
            return form;
        // What a caller gives a package's macro to require is the caller's, and is found from where it wrote it.
        if (packaged && !literal && form[1].Position.File is { } from && !PackagePath.Is(from)) return form;

        var whole = form[1] switch
        {
            StringValue path => FullPath(path.Value, DirectoryOf(file), form[1].Position) is var full && full != path.Value
                ? full
                : null,
            // A module's name in a package's macro means what it means in the package.
            Symbol { Package: null } name when packaged && require && !Libraries.IsReserved(name.Name) =>
                PackageModule(name.Name, file)
                ?? throw RequireForm.NotInPackage(file, ModuleNames.ToFile(name.Name), name.Name, form[1].Position),
            _ => null
        };
        return whole is null
            ? form
            : new List([head, new StringValue(whole) { Position = form[1].Position }, .. form.ToArray()[2..]]);
    }

    // (package "id" "version") loads a NuGet package, as <PackageReference> does in a .csproj.
    private void DefinePackages() =>
        _core.Define("package", new BuiltinFunction("package", (args, at) =>
        {
            if (args is not [StringValue { Value.Length: > 0 } id, StringValue { Value.Length: > 0 } version])
                {
                if (args.Count != 2) throw EvalException.Misused("package expects (package \"id\" \"version\")");
                var wrong = args[0] is StringValue { Value.Length: > 0 } ? 1 : 0;
                throw NotA(wrong, "package", "a string that is not empty", args[wrong]);
            }
            if (!Packages.IsVersion(version.Value))
                throw EvalException.Blaming($"package: {version.ToSyntax()} is not a version",
                    new Blame(1, "package", "a version", version)
                    {
                        Fault = ("Not a version", $"{version.ToSyntax()} is not a version"),
                        Hint = Packages.VersionHint
                    });
            if (PackagePath.Is(FolderOf(at)))
                throw new EvalException("package: a file of a package cannot load packages", at)
                {
                    Explain = where => new Diagnostic("Package form in a package")
                    {
                        Primary = new Label(where, "a library says what it needs in its own package"),
                        Hint = "Make it a PackageReference of the library's .csproj, and remove this form."
                    }
                };
            Packages.Add(id.Value, version.Value, FolderOf(at));
            ReferencePackages([id.Value]);
            return NilValue.Instance;
        }) { Signature = "\"id\" \"version\"", Doc = "Loads a NuGet package, as <PackageReference> does in a .csproj." });

    // load puts what a file defines among the program's own names, which a library may not.
    private static void RefuseLoadInPackage(string path, string name, SourcePosition at)
    {
        if (name != "load" || !PackagePath.Is(path)) return;
        var file = PackagePath.Split(path).File;
        throw new EvalException($"load: {file} is in a package, whose files can only be required", at)
        {
            Explain = where => new Diagnostic("Load in a package")
            {
                Primary = new Label(where, "what this defines would be the program's own"),
                Hint = "Make the file a module, with (module name (export ...)) first, and require it."
            }
        };
    }

    private (SExprBase Result, Module? Module) Load(string path, string name, SourcePosition at)
    {
        RefuseLoadInPackage(path, name, at);
        var text = ReadSource(path, name, at);
        // Counted as a call, so that a file that loads itself is an error rather than a stack overflow.
        EnterCall(at);
        try
        {
            return EvalSource(path, text, _global, name != "load");
        }
        finally
        {
            _depth--;
        }
    }

    private async ValueTask<SExprBase> LoadAsync(SExprBase[] args, SourcePosition at) =>
        (await Carry(LoadAsync(FileArgument("load", args, at), "load", at))).Result;

    private ValueTask<(SExprBase Result, Module? Module)> LoadAsync(string path, string name, SourcePosition at)
    {
        RefuseLoadInPackage(path, name, at);
        var text = ReadSource(path, name, at);
        // As in StartAsync, the depth is that of the thread's stack, so it only counts until the first wait.
        EnterCall(at);
        var outer = _evaluatingFile;
        try
        {
            return EvalSourceAsync(path, text, _global, name != "load");
        }
        finally
        {
            _evaluatingFile = outer;
            _depth--;
        }
    }

    // Only reading the file is the load's own failure; what the file does when it runs is reported as it is.
    private static string ReadSource(string path, string name, SourcePosition at)
    {
        if (Libraries.IsLibrary(path)) return Libraries.Read(path);
        // require has seen that the package has the file.
        if (PackagePath.Is(path)) return PackagePath.Read(path)!;
        if (!File.Exists(path)) throw new EvalException($"{name}: file not found: {path}", at);
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new EvalException($"{name}: {e.Message}", at, e);
        }
    }

    // *args* is what the command line gave the script, after its name.
    internal void DefineArguments(IReadOnlyList<string> args) =>
        _core.Define("*args*", new List(args.Select(a => (SExprBase)new StringValue(a)).ToArray()));

    /// <summary>Reads a file and evaluates each expression in it in the global environment.</summary>
    /// <returns>The value of the last expression.</returns>
    internal SExprBase EvalFile(string path) => EvalSource(path, File.ReadAllText(path), _global, true).Result;

    // A module that ships with Lispish is part of the language, so what a program defines is not seen from inside it.
    // A module of a package is apart from the program in the same way.
    private Environment ModuleScope(string path, ModuleHeader header) =>
        new(Libraries.IsLibrary(path) || PackagePath.Is(path) ? _core : _global) { ModuleName = header.Name };

    // Each expression is evaluated in env: the global scope, or the scope of the module the file is.
    private (SExprBase Result, Module? Module) EvalSource(string path, string text, Environment env, bool allowModule)
    {
        var (expressions, header) = ReadFile(path, text, allowModule);
        if (header is not null) env = ModuleScope(path, header);
        var outer = _evaluatingFile;
        _evaluatingFile = path;
        try
        {
            SExprBase result = NilValue.Instance;
            foreach (var expression in expressions) result = EvalIn(expression, env);
            return (result, header is null ? null : MakeModule(header, path, env));
        }
        finally
        {
            _evaluatingFile = outer;
        }
    }

    private async ValueTask<(SExprBase Result, Module? Module)> EvalSourceAsync(
        string path, string text, Environment env, bool allowModule)
    {
        var (expressions, header) = ReadFile(path, text, allowModule);
        if (header is not null) env = ModuleScope(path, header);
        var outer = _evaluatingFile;
        _evaluatingFile = path;
        try
        {
            SExprBase result = NilValue.Instance;
            foreach (var expression in expressions) result = await Carry(EvalTopAsync(expression, env));
            return (result, header is null ? null : MakeModule(header, path, env));
        }
        finally
        {
            _evaluatingFile = outer;
        }
    }

    // The expressions of a file, placed in it, and its module header if it is one. A file that is a module is evaluated
    // in a scope of its own. Only require may take one, as load would put what it defines in the scope of the code that
    // loads it, which is not what a module is for.
    private (IEnumerable<SExprBase> Expressions, ModuleHeader? Header) ReadFile(
        string path, string text, bool allowModule)
    {
        // A first line such as #!/usr/bin/env lispish is for the shell. Its newline stays, to keep the line numbers.
        if (text.StartsWith("#!", StringComparison.Ordinal))
            text = text.IndexOf('\n') is >= 0 and var end ? text[end..] : "";

        // A library's positions are places for a debugger but, as the core's are, unknown to errors, which are shown where
        // the program called in.
        var file = Libraries.IsLibrary(path)
            ? SourcePosition.InternLibrary(EmbeddedSources.IdOf(path), text)
            : SourcePosition.Intern(path, text);
        IReadOnlyList<SExprBase> expressions = ParseFile(path, text, file);
        ModuleHeader? header = null;
        if (expressions is [List { IsEmpty: false } first, ..] && Is(first.First, "module"))
        {
            if (!allowModule) throw new EvalException($"load: {path} is a module; use require", first.Position);
            header = ReadModuleHeader(first, path);
            expressions = expressions.Skip(1).ToList();
        }

        if (PackagePath.Is(path)) RequireNamedModule(path, header, expressions, file);

        return (expressions, header);
    }

    // A module of a package is named by where it is in the package, as that is how it is found.
    private static void RequireNamedModule(
        string path, ModuleHeader? header, IEnumerable<SExprBase> expressions, int file)
    {
        var (id, _, within) = PackagePath.Split(path);
        var named = ModuleNames.OfFile(within);
        if (header?.Name == named) return;
        var start = header is null ? new SourcePosition(1, 1).In(file) : header.At;
        var reason = header is null
            ? $"the file {within} of the package {id} is not a module"
            : $"the file {within} of the package {id} declares the module {header.Name}";
        throw new EvalException($"require: {reason}, and it is required as {named}", start)
        {
            Explain = where => new Diagnostic("Wrong module name in a package")
            {
                Primary = new Label(where, reason) { Length = header is null ? 1 : 0 },
                Hint = $"The file has to start (module {named} (export ...)). Ask the author of {id} to put this right."
            }
        };
    }

    /// <summary>The expressions of a file, placed in it, or the error of one that does not parse.</summary>
    internal static IReadOnlyList<SExprBase> ParseFile(string path, string text, int file)
    {
        try
        {
            return Parser.ParseAll(text, file, 0);
        }
        catch (ParseException e)
        {
            e.Code = new SourceText(path, text);
            var diagnostic = e.Diagnostic;
            Label InFile(Label label) => label with { At = label.At.In(file) };
            throw new EvalException($"Parse error in {path}: {e.Message}", default, e)
            {
                Details = diagnostic with
                {
                    Primary = InFile(diagnostic.Primary!), Secondary = [..diagnostic.Secondary.Select(InFile)]
                }
            };
        }
    }
}
