using P = Lispish.CoreFormParts;

namespace Lispish;

public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> DefineForms => new()
    {
        ["define"] = new("(define name expr) or (define (name parameter...) [doc] body...)", "Binds name in the current scope, to the value of expr or to a function. A string before more body forms is the function's doc.") { CheckStatically = static (form, scope) => CheckSignature(form, scope), Kernel = new DefinitionForm(), Example = "(define total 0) or (define (add a b) (+ a b))", WrittenParts = ["name", "expr", "parameter", "body"], Fits = static f => f.Length == 3 && f[1] is Symbol || f.Length >= 3 && IsSymbolList(f[1]), Parts = [FormPart.Defines("name"), P.Value("value")], Arity = new(2, 2, "name", "value"), SignatureParts = [P.Parameters("signature"), P.Deferred("body...")] }
    };

    /// <summary>
    /// (define name expr) and (define (name param...) body...) bind name in the current scope and return the symbol,
    /// so the REPL echoes the name. The second form is shorthand for (define name (lambda (param...) body...)), and has
    /// nothing to wait for, as the body is run later.
    /// </summary>
    internal sealed class DefinitionForm : KernelForm
    {
        public override Step Evaluate(EvalContext context, List form)
        {
            var (evaluator, env) = Reach(context);
            if (form.Count >= 2 && form[1] is List { IsEmpty: false } signature)
            {
                if (signature.First is not Symbol { Package: null } functionName)
                    throw Misshapen($"define: expected a function name, got {signature.First.ToSyntax()}", form,
                        signature.First, "this is not a name");
                RequireBindable(functionName);
                env.Define(functionName.Name,
                    MakeClosure(functionName.Name, signature.Rest, form.Rest.Rest, env, form.Position)
                        with { DefinedAt = signature.Position });
                return Step.Value(functionName);
            }

            if (form.Count != 3)
                throw BadForm("define expects (define name expression) or (define (name parameter...) body...)", form, env);
            if (form[1] is not Symbol { Package: null } name)
                throw Misshapen($"define: expected a symbol to define, got {form[1].ToSyntax()}", form, form[1],
                    "this is not a name");

            RequireBindable(name);
            env.Define(name.Name, evaluator.Named(evaluator.Eval(form[2], env), name.Name));
            return Step.Value(name);
        }

        public override bool Waits(List form) => form.Count == 3 && form[1] is Symbol { Package: null };

        public override Wait Begin(Evaluator evaluator, List form, ref Environment env, ref Progress progress)
        {
            RequireBindable((Symbol)form[1]);
            return Wait.For(form[2], env);
        }

        public override Wait Resume(
            Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
        {
            var name = (Symbol)form[1];
            env.Define(name.Name, evaluator.Named(value, name.Name));
            return Wait.Value(name);
        }
    }
}
