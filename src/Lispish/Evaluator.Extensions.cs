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
    public T Use<T>(T extension) where T : ILispishExtension => Use(extension, package: null);

    // A package's extension may not define what is reserved for Lispish.
    private T Use<T>(T extension, PackageLibrary? package) where T : ILispishExtension
    {
        ArgumentNullException.ThrowIfNull(extension);
        ThrowIfDisposed();
        var name = extension.Name;
        FormFaults.Require(
            name is { Length: > 0 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_'),
            "an extension's name is letters, digits, '-', '.' and '_', not \"{0}\"", name);
        // Else a package could hold the name of an extension that Lispish comes to have.
        FormFaults.Require(package is null || !Libraries.IsReserved(name),
            "the extension is named {0}, and names that start lispish. are reserved for Lispish", name);
        lock (_extensions)
        {
            // Again, as disposal takes what is here under this lock, and would not come back for one added after.
            ThrowIfDisposed();
            FormFaults.Require(_extensions.All(e => e.Name != name), "there is an extension named {0} already", name);
            // Kept before it registers, so that what it holds is disposed of though it throws part way.
            _extensions.Add(extension);
        }

        var registrar = new Registrar(this, name, package);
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

    public override SExprBase ToLispish(object? value) => DotNet.ToLispish(value);

    public override object? ToDotNet(SExprBase value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return DotNet.Natural(value);
    }

    public override bool IsFunction(SExprBase value) => IsCallable(value);

    internal override SExprBase EvaluateIn(SExprBase code, object scope) => Eval(code, (Environment)scope);

    internal override object ChildScope(object scope) => new Environment((Environment)scope);

    internal override void BindIn(Symbol name, SExprBase value, object scope)
    {
        var environment = (Environment)scope;
        RequireBindable(name, environment);
        environment.Define(name.Name, value);
    }

    // It does not know where the form is written, which the form's own catch adds.
    internal override SExprBase CallInForm(SExprBase function, SExprBase[] arguments) => IsCallable(function)
        ? CallFromDotNet(function, arguments)
        : throw new NotCallable(function);

    internal override void CountFormStep() => CountStep();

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

    // Whether the name means something to the language already, other than what it is about to be given.
    private bool Means(string name, Taking taking, object? meaning) => taking switch
    {
        Taking.Value => _core.TryLookup(name, out _) || _forms.Contains(name),
        Taking.Type => _core.TryLookupType(name, out _),
        Taking.ModuleAlias => _core.TryLookupModuleAlias(name, out var module) && !ReferenceEquals(module, meaning),
        _ => meaning is string full && (_core.TryLookupAlias(name, out var had) ? had != full
            : DotNet.TryFindType(name, out var named) && !(DotNet.TryFindType(full, out var given) && given == named))
    };

    private static string Reserved(string name) => $"{name} starts lispish., which is reserved for Lispish";

    // package is the one that the extension is from, or null for one that a host gave.
    private sealed class Registrar(Evaluator evaluator, string extension, PackageLibrary? package) : LispishRegistrar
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
            RequireUnreserved(form.Name);
            var native = form as NativeForm;
            FormFaults.Require(native is not null, Prefix("{0} is one of the language's forms already"), form.Name);
            try
            {
                evaluator.DefineForm(native!);
            }
            catch (InvalidOperationException e)
            {
                FormFaults.Refuse(Prefix(e.Message), e);
            }
        }

        public override void Function(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body, string signature, string doc)
        {
            Open();
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(body);
            ArgumentNullException.ThrowIfNull(signature);
            ArgumentException.ThrowIfNullOrWhiteSpace(doc);
            FormFaults.Require(NativeForms.IsName(name),
                Prefix("{0} cannot be the name of a function, as it is not read as a plain name"), name);
            RequireUnreserved(name);
            FormFaults.Require(!evaluator._forms.Contains(name),
                Prefix("there is a form named {0} already, so give the function another name"), name);
            FormFaults.Require(!evaluator._core.TryLookup(name, out _),
                Prefix("{0} is defined already, so give the function another name"), name);

            var declared = CallSignature.Declared(name, signature);
            var shape = ShapeOf(declared);
            var written = declared.ToString();
            var function = HostFunction(name, args => args.Count < shape.Min || args.Count > shape.Max
                // Whatever called it says which call that was, and what it takes.
                ? throw EvalException.Misused($"{name} expects {written}")
                : body(args));
            evaluator._core.Define(name, function with { Signature = declared, Doc = doc });
        }

        public override void AsyncFunction(
            string name, Func<IReadOnlyList<SExprBase>, Task<SExprBase>> body, string signature, string doc)
        {
            ArgumentNullException.ThrowIfNull(body);
            Function(name, args =>
            {
                var task = body(args);
                FormFaults.Require(task is not null, Prefix("{0} gave no task"), name);
                // Refused before it first waited: the call is still at hand, and the argument can be underlined.
                if (task!.IsFaulted && task.Exception!.InnerException is EvalException refused)
                    ExceptionDispatchInfo.Throw(refused);
                return DotNet.ToLispish(task);
            }, signature, doc);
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
                FormFaults.Refuse($"{failed}, at line {e.Line}, column {e.Column}: {e.Detail}", e);
            }

            var added = new HashSet<(string Name, Taking Taking)>();
            string? refused = null;
            var core = evaluator._core;
            core.MayDefine = (name, taking, meaning) =>
            {
                if (package is not null && Libraries.IsReserved(name))
                {
                    refused ??= Reserved(name);
                    return false;
                }

                if (taking == Taking.Change)
                {
                    if (added.Contains((name, Taking.Value))) return true;
                }
                else if (added.Contains((name, taking)) || !evaluator.Means(name, taking, meaning))
                {
                    added.Add((name, taking));
                    return true;
                }

                refused ??= taking switch
                {
                    Taking.Change => $"{name} is defined already, so {fileName} cannot change it",
                    Taking.TypeAlias => $"{name} names a type already, so {fileName} cannot give the name to another",
                    Taking.ModuleAlias =>
                        $"{name} stands for a module already, so {fileName} cannot give the name to another",
                    _ => $"{name} is defined already, so {fileName} cannot define it"
                };
                return false;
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
                    FormFaults.Require(refused is null, Prefix("{0}"), refused);
                    if (error is not null)
                        FormFaults.Refuse($"{failed}, in {Blame.Shown(form)}: {error.Detail}", error);
                }
            }
            finally
            {
                core.MayDefine = null;
            }

            foreach (var (name, taking) in added)
                if (taking == Taking.Value && core.TryLookup(name, out var value) && value is MacroValue { Shape: { } shape })
                    evaluator._forms = evaluator._forms.Declaring(name, shape);
        }

        private void RequireUnreserved(string name) =>
            FormFaults.Require(package is null || !Libraries.IsReserved(name), Prefix("{0}"), Reserved(name));

        private string Prefix(string message) => $"the extension {extension}: {message}";

        private void Open() => FormFaults.Require(
            !_closed, Prefix("it has registered already, and can add nothing more"));
    }
}
