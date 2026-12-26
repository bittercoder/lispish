using System.Reflection;

namespace Lispish;

/// <summary>
/// What a .NET library adds to an evaluator: functions, special forms and Lispish of its own. A host gives one to an
/// evaluator with <c>Evaluator.Use</c>. An extension object belongs to that one evaluator, so what it keeps
/// in its fields is the evaluator's, and if it is <see cref="IDisposable"/> or <see cref="IAsyncDisposable"/> it is
/// disposed with the evaluator. Make a new one for each evaluator.
/// </summary>
public interface ILispishExtension
{
    /// <summary>
    /// What it is called, in errors about it: letters, digits, <c>-</c>, <c>.</c> and <c>_</c>. No two extensions of an
    /// evaluator have one name.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Adds what the extension has. It is called once, before the evaluator runs any code that uses it. If it throws,
    /// the evaluator may have part of what it adds, so dispose of the evaluator.
    /// </summary>
    void Register(LispishRegistrar lispish);
}

/// <summary>What an extension adds itself with. It is good only while <see cref="ILispishExtension.Register"/> runs.</summary>
// A class that only Lispish derives from, so that a member added later breaks nothing that was compiled before.
public abstract class LispishRegistrar
{
    private protected LispishRegistrar()
    {
    }

    /// <summary>The evaluator as the extension may use it, then and later.</summary>
    public abstract LispishHost Host { get; }

    /// <summary>
    /// Has the .NET types that <c>defclass</c> and the like make loaded in the default load context, whatever the host
    /// chose. An extension calls this if what it does with them needs it, as a framework that compiles code against
    /// them does.
    /// </summary>
    public abstract void RequireDefaultLoadContext();

    /// <summary>Adds a special form. Its name must not mean something already.</summary>
    public abstract void Form(Form form);

    /// <summary>
    /// Adds a function, which is part of the language: a program that defines the name sees its own, and what the
    /// extension's Lispish calls is unchanged.
    /// </summary>
    /// <param name="name">What it is called by, which must not mean something already.</param>
    /// <param name="body">Is given the arguments, evaluated, as many as the signature says.</param>
    /// <param name="signature">
    /// The parameters as written in a call, without the name, such as <c>url [timeout]</c> or <c>x &amp; more</c>. A
    /// call with too few or too many is refused by it, before the body is run, and help shows it.
    /// </param>
    /// <param name="doc">What it does.</param>
    public abstract void Function(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body, string signature, string doc);

    /// <summary>
    /// Adds a function that gives a task, which a program waits for with <c>(await (name ...))</c> without blocking
    /// the thread.
    /// </summary>
    public abstract void AsyncFunction(string name, Func<IReadOnlyList<SExprBase>, Task<SExprBase>> body, string signature, string doc);

    /// <summary>
    /// Evaluates Lispish as part of the language, for functions and macros that are easier to write in it. It may use
    /// what was added before it, and may not define a name the language has. An error in it is shown where a program
    /// called into it.
    /// <para>
    /// Give the same text to every evaluator, and do not build it from what differs between them: each distinct text is
    /// kept for as long as the process runs, and there is room for only a couple of hundred.
    /// </para>
    /// </summary>
    /// <param name="fileName">What the source is called, such as <c>web.lsp</c>.</param>
    public abstract void Source(string fileName, string text);
}

/// <summary>What an extension may ask of the evaluator that it was added to.</summary>
public abstract class LispishHost
{
    private protected LispishHost()
    {
    }

    // What an EvalContext asks of the evaluator. A scope is the evaluator's own.
    internal abstract SExprBase EvaluateIn(SExprBase code, object scope);
    internal abstract object ChildScope(object scope);
    internal abstract void BindIn(Symbol name, SExprBase value, object scope);
    internal abstract SExprBase CallInForm(SExprBase function, SExprBase[] arguments);
    internal abstract void CountFormStep();

    /// <summary>A .NET value as Lispish sees it.</summary>
    public abstract SExprBase ToLispish(object? value);

    /// <summary>
    /// The .NET value that a Lispish value is most like, such as a <see cref="long"/> for an Integer, or the object of a
    /// .NET object that a program made. One with no equivalent, such as a list or a function, is given back as it is.
    /// </summary>
    public abstract object? ToDotNet(SExprBase value);

    /// <summary>Whether the value is a function, which <see cref="Call"/> can call.</summary>
    public abstract bool IsFunction(SExprBase value);

    /// <summary>Calls a Lispish function, from any thread.</summary>
    public abstract SExprBase Call(SExprBase function, params SExprBase[] arguments);

    /// <summary>Calls a function that gives a task, and awaits it without blocking the thread.</summary>
    public abstract Task<SExprBase> CallAsync(SExprBase function, params SExprBase[] arguments);

    /// <summary>What the language binds the name to, whatever the program defines, or null.</summary>
    public abstract SExprBase? LanguageValue(string name);

    /// <summary>The assemblies of the .NET types that have been made by this evaluator.</summary>
    public abstract IEnumerable<Assembly> CurrentAssemblies();

    /// <summary>The extension of this type that the evaluator was given, or null.</summary>
    public abstract T? Extension<T>() where T : class, ILispishExtension;
}
