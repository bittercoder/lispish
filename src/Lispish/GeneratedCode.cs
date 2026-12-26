namespace Lispish;

// Code that the evaluator writes for itself. It says lisp/, as a program may define fn.
internal static class GeneratedCode
{
    public static List Function(bool isAsync, IEnumerable<SExprBase> parameters, IEnumerable<SExprBase> body) =>
        new([new Symbol(isAsync ? "lisp/fn-async" : "lisp/fn"), VectorValue.Of(parameters), .. body]);
}
