using System.Runtime.ExceptionServices;

namespace Lispish;

// What .NET code adds to an evaluator, and keeps as long as the evaluator does.
public sealed partial class Evaluator : LispishHost
{
    private readonly System.Collections.Generic.List<ILispishExtension> _extensions = [];

    /// <summary>
    /// Gives this evaluator an extension, which adds what it has and is then the evaluator's. Do it before evaluating
    /// code that uses it.
    /// </summary>
    /// <returns>The extension.</returns>
    /// <exception cref="InvalidOperationException">
    /// There is an extension of the name already, or something it adds cannot be added.
    /// </exception>
    public T Use<T>(T extension) where T : ILispishExtension
    {
        ArgumentNullException.ThrowIfNull(extension);
        ThrowIfDisposed();
        var name = extension.Name;
        NativeForms.Require(
            name is { Length: > 0 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_'),
            "an extension's name is letters, digits, '-', '.' and '_', not \"{0}\"", name);
        lock (_extensions)
        {
            NativeForms.Require(_extensions.All(e => e.Name != name), "there is an extension named {0} already", name);
            // Kept before it registers, so that what it holds is disposed of though it throws part way.
            _extensions.Add(extension);
        }

        var registrar = new Registrar(this, name);
        try
        {
            extension.Register(registrar);
        }
        finally
        {
            registrar.Close();
        }

        return extension;
    }

    public override T? Extension<T>() where T : class
    {
        lock (_extensions) return _extensions.OfType<T>().FirstOrDefault();
    }

    public override SExprBase? LanguageValue(string name) => CoreValue(name);

    public override Task<SExprBase> CallAsync(SExprBase function, params SExprBase[] arguments) =>
        CallAndAwait(function, arguments);

    public override SExprBase ToLispish(object? value) => DotNet.ToLispish(value);

    // The last added first, as it may rest on what was added before it. All of them are, whichever fail.
    private void DisposeExtensions()
    {
        ILispishExtension[] extensions;
        lock (_extensions)
        {
            extensions = [.. _extensions];
            _extensions.Clear();
        }

        System.Collections.Generic.List<Exception>? failed = null;
        for (var i = extensions.Length - 1; i >= 0; i--)
            try
            {
                if (extensions[i] is IDisposable disposable) disposable.Dispose();
                else if (extensions[i] is IAsyncDisposable later) later.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception e)
            {
                (failed ??= []).Add(new InvalidOperationException(
                    $"the extension {extensions[i].Name} failed as it was disposed of: {e.Message}", e));
            }

        if (failed is not null) ExceptionDispatchInfo.Throw(failed is [var only] ? only : new AggregateException(failed));
    }

    private sealed class Registrar(Evaluator evaluator, string extension) : LispishRegistrar
    {
        private bool _closed;

        public void Close() => _closed = true;

        public override LispishHost Host => evaluator;

        public override void RequireDefaultLoadContext()
        {
            Open();
            evaluator.DefaultAssemblyLoadContext = AssemblyLoadContextKind.Default;
        }

        public override void Form(Form form)
        {
            Open();
            ArgumentNullException.ThrowIfNull(form);
            var native = form as NativeForm;
            NativeForms.Require(native is not null, Prefix("{0} is one of the language's forms already"), form.Name);
            try
            {
                evaluator.DefineForm(native!);
            }
            catch (InvalidOperationException e)
            {
                NativeForms.Refuse(Prefix(e.Message), e);
            }
        }

        public override void Function(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body, string signature, string doc)
        {
            Open();
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(body);
            ArgumentNullException.ThrowIfNull(signature);
            ArgumentException.ThrowIfNullOrWhiteSpace(doc);
            NativeForms.Require(NativeForms.IsName(name),
                Prefix("{0} cannot be the name of a function, as it is not read as a plain name"), name);
            NativeForms.Require(!evaluator._forms.Contains(name),
                Prefix("there is a form named {0} already, so give the function another name"), name);
            NativeForms.Require(!evaluator._core.TryLookup(name, out _),
                Prefix("{0} is defined already, so give the function another name"), name);

            var shape = ShapeOf(signature);
            var written = signature.Length == 0 ? $"({name})" : $"({name} {signature})";
            var function = HostFunction(name, args => args.Count < shape.Min || args.Count > shape.Max
                // Whatever called it says which call that was, and what it takes.
                ? throw EvalException.Misused($"{name} expects {written}")
                : body(args));
            evaluator._core.Define(name, function with { Signature = signature, Doc = doc });
        }

        public override void AsyncFunction(
            string name, Func<IReadOnlyList<SExprBase>, Task<SExprBase>> body, string signature, string doc)
        {
            ArgumentNullException.ThrowIfNull(body);
            Function(name, args =>
            {
                var task = body(args);
                NativeForms.Require(task is not null, Prefix("{0} gave no task"), name);
                // Refused before it first waited: the call is still at hand, and the argument can be underlined.
                if (task!.IsFaulted && task.Exception!.InnerException is EvalException refused)
                    ExceptionDispatchInfo.Throw(refused);
                return DotNet.ToLispish(Explained(task));
            }, signature, doc);
        }

        // One refused later has no call to read, but still says what was expected and what was given.
        private static async Task<SExprBase> Explained(Task<SExprBase> task)
        {
            EvalException refused;
            try
            {
                return await task.ConfigureAwait(false);
            }
            catch (EvalException e) when (e is { Position.IsKnown: false, Blame: { } blame })
            {
                refused = new EvalException(e.Detail, default, e.InnerException) { Explain = _ => blame.Explain(mapped: false) };
            }

            // Out of the catch, so that the stack says where it was raised.
            throw refused;
        }

        public override void Source(string fileName, string text)
        {
            Open();
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
            ArgumentNullException.ThrowIfNull(text);
            // Its positions are kept but not shown, as those of the core library are.
            var file = SourcePosition.InternEmbedded($"{EmbeddedSources.Scheme}/ext/{extension}/{fileName}", text);
            var failed = Prefix($"{fileName} could not be loaded");
            System.Collections.Generic.List<SExprBase> forms = null!;
            try
            {
                forms = [.. Parser.ParseAll(text, file, 0)];
            }
            catch (ParseException e)
            {
                NativeForms.Refuse($"{failed}, at line {e.Line}, column {e.Column}: {e.Detail}", e);
            }

            var added = new HashSet<(string Name, bool Type)>();
            string? taken = null;
            var core = evaluator._core;
            core.MayDefine = (name, type) =>
            {
                if (added.Contains((name, type))) return true;
                var had = type ? core.TryLookupType(name, out _)
                    : core.TryLookup(name, out _) || evaluator._forms.Contains(name);
                if (had) taken ??= name;
                else added.Add((name, type));
                return !had;
            };
            try
            {
                foreach (var form in forms)
                {
                    EvalException? error = null;
                    try
                    {
                        evaluator.EvalInCore(form);
                    }
                    catch (EvalException e)
                    {
                        error = e;
                    }

                    // Before any error, which may have come of passing over the definition.
                    NativeForms.Require(taken is null, Prefix($"{{0}} is defined already, so {fileName} cannot define it"),
                        taken);
                    if (error is not null)
                        NativeForms.Refuse($"{failed}, in {Blame.Shown(form)}: {error.Detail}", error);
                }
            }
            finally
            {
                core.MayDefine = null;
            }

            foreach (var (name, type) in added)
                if (!type && core.TryLookup(name, out var value) && value is MacroValue { Shape: { } shape })
                    evaluator._forms = evaluator._forms.Declaring(name, shape);
        }

        private string Prefix(string message) => $"the extension {extension}: {message}";

        private void Open() => NativeForms.Require(
            !_closed, Prefix("it has registered already, and can add nothing more"));
    }
}
