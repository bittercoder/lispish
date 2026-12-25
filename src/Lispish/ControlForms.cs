using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// The forms that choose what is evaluated. do is run here, and cond by the evaluator; the others have classes.
/// </summary>
internal static class ControlForms
{
    public static Dictionary<string, Evaluator.SpecialForm> Forms => new()
    {
        ["if"] = Evaluator.CheckedByParts(new("(if test then [else])", "Evaluates then if test is true, and otherwise else.") { Kernel = new Evaluator.IfForm(), Example = "(if (> x 0) \"more\" \"none\")", Parts = [P.Value("test"), FormPart.Code("value for when it is true") with { Word = "then" }, FormPart.Code("[value for when it is not]") with { Word = "else" }], Layout = FormLayout.Choice }),
        ["let"] = new("(let (name value...) body...)", "Evaluates the body with each name bound to its value, in order.") { Kernel = new Evaluator.LetForm(), CheckStatically = static (form, scope) => Evaluator.CheckLet(form, scope), Redefinable = Redefinition.ByModuleMacro, Example = "(let (x 1 y 2) (+ x y))", WrittenParts = ["name", "value", "body"], Fits = static f => f.Length >= 3 && Evaluator.IsBindings(f[1]), Parts = [P.Bindings(FormPart.Code("value")), FormPart.Code("body...")], Layout = FormLayout.Block },
        ["cond"] = new("(cond test result...)", "Evaluates the result of the first test that is true, and gives nil if none is.") { Evaluate = static (context, form) => context.Tail(context.KernelEvaluator.SelectClause(form, context.KernelScope)), CheckStatically = static (form, scope) => Evaluator.CheckCond(form, scope), Redefinable = Redefinition.ByModuleMacro, Example = "(cond (> x 0) :more true :none)", Parts = [FormPart.Code("[test and result...]")], Arity = Evaluator.Arity.Unchecked, Waiting = Waiting.Cond, Layout = FormLayout.Pairs },
        ["and"] = new("(and expr...)", "Evaluates each expression in order, and gives the first value that is false, or else the last one.") { Kernel = new Evaluator.AndOrForm(stopWhen: false), WrittenParts = ["expr"], Parts = [FormPart.Code("[expr...]")], Layout = FormLayout.Choice },
        ["or"] = new("(or expr...)", "Evaluates each expression in order, and gives the first value that is true, or else the last one.") { Kernel = new Evaluator.AndOrForm(stopWhen: true), WrittenParts = ["expr"], Parts = [FormPart.Code("[expr...]")], Layout = FormLayout.Choice },
        ["do"] = new("(do expr...)", "Evaluates each expression in order, and gives the last.") { Evaluate = static (context, form) => Do(context, form), WrittenParts = ["expr", "body"], Parts = [P.Value("[expr...]") with { IsBody = true }], Waiting = Waiting.Do }
    };

    // The branch of an if that its test chooses, which the walk for code that awaits takes too. A missing else is nil.
    public static SExprBase Branch(List form, SExprBase test)
    {
        if (Evaluator.IsTruthy(test)) return form[2];
        return form.Count == 4 ? form[3] : NilValue.Instance;
    }

    // (do expr...) evaluates each expression and gives the last.
    public static Step Do(EvalContext context, List form) => context.TailBody(form.Rest);
}
