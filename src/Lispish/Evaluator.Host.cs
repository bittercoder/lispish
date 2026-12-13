using System.Reflection;

namespace Lispish;

// What a program that hosts the evaluator, such as a web server, needs: to add functions, to call functions, and to
// move values to and from .NET.
public sealed partial class Evaluator
{
    /// <summary>Adds a function written in C# to the global scope.</summary>
    public void Define(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body) => DefineBuiltin(name, body);

    /// <summary>Calls a Lispish function, from any thread.</summary>
    public SExprBase Call(SExprBase function, params SExprBase[] arguments) => CallFromDotNet(function, arguments);

    /// <summary>Evaluates every expression in the text, in the global scope, and gives the last result.</summary>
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
