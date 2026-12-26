using System.Collections.Immutable;
using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (macroexpand-1 code) expands the value of code once if it is a call of a macro, (macroexpand code) until it is not,
/// and (macroexpand-all code) also expands the calls inside it.
/// </summary>
internal abstract class MacroexpandBaseForm(string name) : KernelForm(name)
{
    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        Check(form);
        return Step.Value(Expand(evaluator, context.Eval(form[1]), env));
    }

    protected abstract SExprBase Expand(Evaluator evaluator, SExprBase code, Environment env);

    protected static void Check(List form)
    {
        if (form.Count != 2) throw Evaluator.Misshapen($"{((Symbol)form.First).Name} takes exactly one argument", form);
    }
}

internal sealed class MacroexpandOnceForm() : MacroexpandBaseForm("macroexpand-1")
{
    protected override Evaluator.SpecialForm Describe() => new("(macroexpand-1 code)", "Evaluates code, which is a list that may call a macro, and expands the call once.")
    {
        CheckStatically = static (_, form) => Check(form),
        Parts = [P.Value("code")],
        Arity = Evaluator.Arity.Unchecked
    };

    protected override SExprBase Expand(Evaluator evaluator, SExprBase code, Environment env) =>
        evaluator.TryExpandOnce(code, env, out var once) ? once : code;
}

internal sealed class MacroexpandForm() : MacroexpandBaseForm("macroexpand")
{
    protected override Evaluator.SpecialForm Describe() => new("(macroexpand code)", "Evaluates code, and expands it until it is not a call of a macro.")
    {
        CheckStatically = static (_, form) => Check(form),
        Parts = [P.Value("code")],
        Arity = Evaluator.Arity.Unchecked
    };

    protected override SExprBase Expand(Evaluator evaluator, SExprBase code, Environment env) =>
        evaluator.ExpandWhole(code, env);
}

internal sealed class MacroexpandAllForm() : MacroexpandBaseForm("macroexpand-all")
{
    protected override Evaluator.SpecialForm Describe() => new("(macroexpand-all code)", "Evaluates code, and expands the calls of macros inside it too.")
    {
        CheckStatically = static (_, form) => Check(form),
        Parts = [P.Value("code")],
        Arity = Evaluator.Arity.Unchecked
    };

    protected override SExprBase Expand(Evaluator evaluator, SExprBase code, Environment env) =>
        evaluator.ExpandAll(code, env, ImmutableHashSet<string>.Empty, 0);
}
