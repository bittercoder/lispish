namespace Lispish;

public sealed partial class Evaluator
{
    // The files that require has evaluated, and those it is evaluating. The lock is held while a file is evaluated, so
    // that another thread requiring it waits until what it defines is there.
    private readonly Lock _requiring = new();
    private readonly Dictionary<string, bool> _required = new(StringComparer.Ordinal);

    // (load "path") evaluates a file and gives its last value. (require "path") evaluates it only if it has not been.
    private void DefineFiles()
    {
        DefineFileFunction("load", (path, at) => Load(path, "load", at));
        DefineFileFunction("require", (path, at) =>
        {
            lock (_requiring)
            {
                if (_required.TryGetValue(path, out var done))
                    return done ? NilValue.Instance : throw new EvalException($"require: circular reference to {path}", at);

                _required[path] = false;
                try
                {
                    Load(path, "require", at);
                    _required[path] = true;
                }
                finally
                {
                    if (!_required[path]) _required.Remove(path);
                }

                return NilValue.Instance;
            }
        });
    }

    // (package "id" "version") loads a NuGet package, as <PackageReference> does in a .csproj.
    private void DefinePackages() =>
        _global.Define("package", new BuiltinFunction("package", (args, at) =>
        {
            if (args is not [StringValue { Value.Length: > 0 } id, StringValue { Value.Length: > 0 } version])
                throw new EvalException("package expects (package \"id\" \"version\")", at);
            Packages.Add(id.Value, version.Value, FolderOf(at));
            return NilValue.Instance;
        }));

    // A function of a path, which is relative to the folder of the file it is written in.
    private void DefineFileFunction(string name, Func<string, SourcePosition, SExprBase> body) =>
        _global.Define(name, new BuiltinFunction(name, (args, at) => args is [StringValue path]
            ? body(Path.GetFullPath(path.Value, FolderOf(at)), at)
            : throw new EvalException($"{name} expects ({name} \"path\")", at)));

    private static string FolderOf(SourcePosition at) =>
        at.File is { } file ? Path.GetDirectoryName(file)! : Directory.GetCurrentDirectory();

    private SExprBase Load(string path, string name, SourcePosition at)
    {
        if (!File.Exists(path)) throw new EvalException($"{name}: file not found: {path}", at);

        // Counted as a call, so that a file that loads itself is an error rather than a stack overflow.
        EnterCall(at);
        try
        {
            return EvalFile(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new EvalException($"{name}: {e.Message}", at, e);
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
    internal SExprBase EvalFile(string path)
    {
        var text = File.ReadAllText(path);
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

        SExprBase result = NilValue.Instance;
        foreach (var expression in expressions)
            result = Eval(expression.MapPositions(at => at.IsKnown ? at.In(path) : at));
        return result;
    }
}
