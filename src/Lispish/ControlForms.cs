using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// The forms that choose what is evaluated. Those run here use only what an <see cref="EvalContext"/> gives; let and
/// cond are declared with them, and the evaluator still runs them itself.
/// </summary>
internal static class ControlForms
{
    public static Dictionary<string, Evaluator.SpecialForm> Forms => new()
    {
        ["if"] = Evaluator.CheckedByParts(new("(if test then [else])", "Evaluates then if test is true, and otherwise else.") { Evaluate = static (context, form) => If(context, form), Example = "(if (> x 0) \"more\" \"none\")", Parts = [P.Value("test"), FormPart.Code("value for when it is true") with { Word = "then" }, FormPart.Code("[value for when it is not]") with { Word = "else" }], Waiting = Waiting.If, Layout = FormLayout.Choice }),
        ["let"] = new("(let (name value...) body...)", "Evaluates the body with each name bound to its value, in order.") { Evaluate = static (context, form) => context.KernelEvaluator.EnterLet(form, context.KernelScope), CheckStatically = static (form, scope) => Evaluator.CheckLet(form, scope), Redefinable = Redefinition.ByModuleMacro, Example = "(let (x 1 y 2) (+ x y))", WrittenParts = ["name", "value", "body"], Fits = static f => f.Length >= 3 && Evaluator.IsBindings(f[1]), Parts = [P.Bindings(FormPart.Code("value")), FormPart.Code("body...")], Waiting = Waiting.Let, Layout = FormLayout.Block },
        ["cond"] = new("(cond test result...)", "Evaluates the result of the first test that is true, and gives nil if none is.") { Evaluate = static (context, form) => context.Tail(context.KernelEvaluator.SelectClause(form, context.KernelScope)), CheckStatically = static (form, scope) => Evaluator.CheckCond(form, scope), Redefinable = Redefinition.ByModuleMacro, Example = "(cond (> x 0) :more true :none)", Parts = [FormPart.Code("[test and result...]")], Arity = Evaluator.Arity.Unchecked, Waiting = Waiting.Cond, Layout = FormLayout.Pairs },
        ["and"] = new("(and expr...)", "Evaluates each expression in order, and gives the first value that is false, or else the last one.") { Evaluate = static (context, form) => And(context, form), WrittenParts = ["expr"], Parts = [FormPart.Code("[expr...]")], Waiting = Waiting.And, Layout = FormLayout.Choice },
        ["or"] = new("(or expr...)", "Evaluates each expression in order, and gives the first value that is true, or else the last one.") { Evaluate = static (context, form) => Or(context, form), WrittenParts = ["expr"], Parts = [FormPart.Code("[expr...]")], Waiting = Waiting.Or, Layout = FormLayout.Choice },
        ["do"] = new("(do expr...)", "Evaluates each expression in order, and gives the last.") { Evaluate = static (context, form) => Do(context, form), WrittenParts = ["expr", "body"], Parts = [P.Value("[expr...]") with { IsBody = true }], Waiting = Waiting.Do }
    };

    // (if test then [else]) evaluates the test and carries on with the branch it takes. Its check is made first.
    public static Step If(EvalContext context, List form) =>
        context.Tail(Branch(form, context.Eval(form[1])));

    // The branch of an if that its test chooses, which the walk for code that awaits takes too. A missing else is nil.
    public static SExprBase Branch(List form, SExprBase test)
    {
        if (Evaluator.IsTruthy(test)) return form[2];
        return form.Count == 4 ? form[3] : NilValue.Instance;
    }

    // (do expr...) evaluates each expression and gives the last.
    public static Step Do(EvalContext context, List form) => context.TailBody(form.Rest);

    public static Step And(EvalContext context, List form) => AndOr(context, form, stopWhen: false);

    public static Step Or(EvalContext context, List form) => AndOr(context, form, stopWhen: true);

    // (and expr...) and (or expr...) stop at the first value that decides the answer, which is false for "and" and
    // true for "or", and give it. If none before the last does, the last expression is carried on with.
    private static Step AndOr(EvalContext context, List form, bool stopWhen)
    {
        var rest = form.Rest;
        if (rest.IsEmpty) return Step.Value(stopWhen ? NilValue.Instance : BooleanValue.True);

        for (; !rest.Rest.IsEmpty; rest = rest.Rest)
        {
            var value = context.Eval(rest.First);
            if (Evaluator.IsTruthy(value) == stopWhen) return Step.Value(value);
        }

        return context.Tail(rest.First);
    }
}
