namespace Lispish;

public sealed partial class Evaluator
{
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
