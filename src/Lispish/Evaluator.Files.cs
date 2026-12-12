namespace Lispish;

public sealed partial class Evaluator
{
    // The files that require has evaluated or is evaluating, and what each thread is waiting for. The gate is not held
    // while a file is evaluated, as it may wait for another thread that requires something.
    private readonly object _gate = new();
    private readonly Dictionary<string, Requirement> _required = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Requirement> _awaited = [];

    // The file that declared each module's name, so that two files cannot be the same module. Guarded by the gate.
    private readonly Dictionary<string, string> _moduleNames = new(StringComparer.Ordinal);

    private sealed class Requirement
    {
        public int Owner { get; } = System.Environment.CurrentManagedThreadId;
        public bool Done { get; set; }
        public Module? Module { get; set; }
    }

    // The file this thread is evaluating, for a path that is passed to load by code that has no file.
    [ThreadStatic] private static string? _evaluatingFile;

    // (load "path") evaluates a file and gives its last value. (require "path") evaluates it only if it has not been.
    private void DefineFiles()
    {
        DefineFileFunction("load", (path, at) => Load(path, "load", at).Result);
    }

    // Evaluates a file once, however often it is asked for. Gives the module it is, or null if it is not one.
    private Module? RequireFile(string path, SourcePosition at)
    {
        var thread = System.Environment.CurrentManagedThreadId;
        Requirement mine;
        lock (_gate)
        {
            while (_required.TryGetValue(path, out var other))
            {
                if (other.Done) return other.Module;
                if (WaitsFor(other, thread))
                    throw new EvalException($"require: circular reference to {path}", at);

                // Another thread is evaluating it, so what it defines is not all there yet.
                _awaited[thread] = other;
                Monitor.Wait(_gate);
                _awaited.Remove(thread);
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
        }
    }

    // Whether waiting for a requirement would be waiting for the thread itself, directly or through other threads.
    private bool WaitsFor(Requirement? requirement, int thread)
    {
        while (requirement is { Done: false })
        {
            if (requirement.Owner == thread) return true;
            requirement = _awaited.GetValueOrDefault(requirement.Owner);
        }

        return false;
    }

    // A function of a path, which is relative to the folder of the file it is written in.
    private void DefineFileFunction(string name, Func<string, SourcePosition, SExprBase> body) =>
        _global.Define(name, new BuiltinFunction(name, (args, at) => args is [StringValue path]
            ? body(Path.GetFullPath(path.Value, FolderOf(at)), at)
            : throw new EvalException($"{name} expects ({name} \"path\")", at)));

    private static string FolderOf(SourcePosition at) =>
        (at.File ?? _evaluatingFile) is { } file ? Path.GetDirectoryName(file)! : Directory.GetCurrentDirectory();

    // A template's code is placed where its macro is called, so a path written in a template is made whole while the
    // file it was written in is still known.
    // Only where load and require are still the functions that read files: a form is data where they are named otherwise.
    private static List ResolvePath(List form, SourcePosition written, Environment env) =>
        written.File is { } file
        && form is { Count: 2, First: Symbol { Package: null, Name: "load" or "require" } head }
        && (head.Name == "require"
            || env.TryLookup(head.Name, out var bound) && bound is BuiltinFunction builtin && builtin.Name == head.Name)
        && form[1] is StringValue path
            ? new List(head, new StringValue(Path.GetFullPath(path.Value, Path.GetDirectoryName(file)!))
                { Position = form[1].Position })
            : form;

    // (package "id" "version") loads a NuGet package, as <PackageReference> does in a .csproj.
    private void DefinePackages() =>
        _global.Define("package", new BuiltinFunction("package", (args, at) =>
        {
            if (args is not [StringValue { Value.Length: > 0 } id, StringValue { Value.Length: > 0 } version])
                throw new EvalException("package expects (package \"id\" \"version\")", at);
            Packages.Add(id.Value, version.Value, FolderOf(at));
            return NilValue.Instance;
        }));

    private (SExprBase Result, Module? Module) Load(string path, string name, SourcePosition at)
    {
        if (!File.Exists(path)) throw new EvalException($"{name}: file not found: {path}", at);

        // Counted as a call, so that a file that loads itself is an error rather than a stack overflow.
        EnterCall(at);
        try
        {
            // Only reading the file is the load's own failure; what the file does when it runs is reported as it is.
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new EvalException($"{name}: {e.Message}", at, e);
            }

            return EvalSource(path, text, _global, name != "load");
        }
        finally
        {
            _depth--;
        }
    }

    // *args* is what the command line gave the script, after its name.
    internal void DefineArguments(IReadOnlyList<string> args) =>
        _global.Define("*args*", new List(args.Select(a => (SExprBase)new StringValue(a)).ToArray()));

    /// <summary>Reads a file and evaluates each expression in it in the global environment.</summary>
    /// <returns>The value of the last expression.</returns>
    internal SExprBase EvalFile(string path) => EvalSource(path, File.ReadAllText(path), _global, true).Result;

    // Each expression is evaluated in env: the global scope, or the scope of the module the file is.
    // A file that is a module is evaluated in a scope of its own. Only require may take one, as load would put what it
    // defines in the scope of the code that loads it, which is not what a module is for.
    private (SExprBase Result, Module? Module) EvalSource(string path, string text, Environment env, bool allowModule)
    {
        // A first line such as #!/usr/bin/env lispish is for the shell. Its newline stays, to keep the line numbers.
        if (text.StartsWith("#!", StringComparison.Ordinal))
            text = text.IndexOf('\n') is >= 0 and var end ? text[end..] : "";

        IReadOnlyList<SExprBase> expressions;
        try
        {
            expressions = Parser.ParseAll(text);
        }
        catch (ParseException e)
        {
            throw new EvalException($"Parse error in {path}: {e.Message}", default, e);
        }

        var file = SourcePosition.Intern(path);
        var outer = _evaluatingFile;
        _evaluatingFile = path;
        try
        {
            ModuleHeader? header = null;
            if (expressions is [List { IsEmpty: false, First: Symbol { Package: null, Name: "module" } } first, ..])
            {
                if (!allowModule) throw new EvalException($"load: {path} is a module; use require", first.Position);
                header = ReadModuleHeader(first, path);
                env = new Environment(_global) { ModuleName = header.Name };
                expressions = expressions.Skip(1).ToList();
            }

            SExprBase result = NilValue.Instance;
            foreach (var expression in expressions)
                result = EvalIn(expression.MapPositions(at => at.IsKnown ? at.In(file) : at), env);
            return (result, header is null ? null : MakeModule(header, path, env));
        }
        finally
        {
            _evaluatingFile = outer;
        }
    }
}
