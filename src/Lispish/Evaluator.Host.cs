using System.Reflection;

namespace Lispish;

// What a program that hosts the evaluator, such as a web server, needs: to add functions, to call functions, and to
// move values to and from .NET.
public sealed partial class Evaluator
{
    /// <summary>
    /// Adds a function written in C# to the global scope. One with the name of a function of the language is called by
    /// the program, and leaves what the language itself calls as it was.
    /// </summary>
    /// <remarks>
    /// An exception that is <see cref="IOffersFixes"/> becomes an <see cref="EvalException"/> at the call, which keeps
    /// it as its cause, so that its fixes are shown.
    /// </remarks>
    public void Define(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body) =>
        _global.Define(name, HostFunction(name, body));

    internal void EvalInCore(SExprBase expression) => EvalIn(expression, _core);

    private static BuiltinFunction HostFunction(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body) =>
        Builtin(name, args =>
        {
            try
            {
                return body(args);
            }
            catch (Exception e) when (e is IOffersFixes and not EvalException)
            {
                throw new EvalException(e.Message, default, e);
            }
        });

    // A host that calls a function of the language takes it from here, and does not evaluate its name where the
    // program's definitions are seen.
    public override SExprBase? LanguageValue(string name) => _core.TryLookup(name, out var value) ? value : null;

    // What awaits the task this gives does not carry on inside the evaluation that completes it.
    public override Task<SExprBase> CallAsync(SExprBase function, params SExprBase[] arguments) =>
        Started(mustNotWait: true, async () => await Carry(AwaitValue(Call(function, arguments), List.Empty)));

    /// <summary>Calls a Lispish function, from any thread.</summary>
    public override SExprBase Call(SExprBase function, params SExprBase[] arguments) => CallFromDotNet(function, arguments);

    /// <summary>
    /// Evaluates every expression in the text, in the global scope, and gives the last result. Each call reads its text
    /// as a file is read: a require of a module that brings a reader, such as lispish.common-lisp, changes how the rest
    /// of that text is read, and not the text of later calls.
    /// </summary>
    public SExprBase EvalAll(string source)
    {
        SExprBase result = NilValue.Instance;
        foreach (var expression in SourceStore.Parse(source)) result = Eval(expression);
        return result;
    }

    /// <summary>A .NET value as Lispish sees it.</summary>
    public static SExprBase FromDotNet(object? value) => DotNet.ToLispish(value);

    /// <summary>The assemblies that <c>defclass</c> has made, for frameworks that find types by scanning assemblies.</summary>
    public static IEnumerable<Assembly> DefinedAssemblies() => DotNet.DefinedAssemblies();
}
