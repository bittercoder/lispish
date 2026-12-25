using P = Lispish.CoreFormParts;

namespace Lispish;

public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> DefineForms => new()
    {
        ["define"] = new("(define name expr) or (define (name parameter...) [doc] body...)", "Binds name in the current scope, to the value of expr or to a function. A string before more body forms is the function's doc.") { CheckStatically = static (form, scope) => CheckSignature(form, scope), Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalDefine(form, context.KernelScope)), Example = "(define total 0) or (define (add a b) (+ a b))", WrittenParts = ["name", "expr", "parameter", "body"], Fits = static f => f.Length == 3 && f[1] is Symbol || f.Length >= 3 && IsSymbolList(f[1]), Parts = [FormPart.Defines("name"), P.Value("value")], Arity = new(2, 2, "name", "value"), SignatureParts = [P.Parameters("signature"), P.Deferred("body...")], Waiting = Waiting.Define }
    };

    // (define name expr) and (define (name param...) body...) bind name in the current scope and return the symbol,
    // so the REPL echoes the name. The second form is shorthand for (define name (lambda (param...) body...)).
    private SExprBase EvalDefine(List list, Environment env)
    {
        if (list.Count >= 2 && list[1] is List { IsEmpty: false } signature)
        {
            if (signature.First is not Symbol { Package: null } functionName)
                throw Misshapen($"define: expected a function name, got {signature.First.ToSyntax()}", list,
                    signature.First, "this is not a name");
            RequireBindable(functionName);
            env.Define(functionName.Name,
                MakeClosure(functionName.Name, signature.Rest, list.Rest.Rest, env, list.Position)
                    with { DefinedAt = signature.Position });
            return functionName;
        }

        if (list.Count != 3)
            throw BadForm("define expects (define name expression) or (define (name parameter...) body...)", list, env);
        if (list[1] is not Symbol { Package: null } name)
            throw Misshapen($"define: expected a symbol to define, got {list[1].ToSyntax()}", list, list[1],
                "this is not a name");

        RequireBindable(name);
        env.Define(name.Name, Named(Eval(list[2], env), name.Name));
        return name;
    }
}
