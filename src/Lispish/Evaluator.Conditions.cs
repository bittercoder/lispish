namespace Lispish;

// A condition is true or false. nil and other values are asked about with some?, nil? or ??.
public sealed partial class Evaluator
{
    /// <summary>What a condition written as <paramref name="code"/> in <paramref name="form"/> answered.</summary>
    internal static bool Condition(SExprBase value, SExprBase code, List form) =>
        value is BooleanValue answer ? answer.Value : throw NotCondition(value, code, form);

    /// <summary>What a predicate that <paramref name="function"/> called at <paramref name="at"/> answered.</summary>
    internal static bool Answer(SExprBase value, string function, SourcePosition at) =>
        value is BooleanValue answer ? answer.Value : throw NotAnswer(value, function, at);

    internal static EvalException NotCondition(SExprBase value, SExprBase code, List form)
    {
        var at = code.Position.IsKnown ? code.Position : form.Position;
        return NotBoolean($"the condition {Blame.ShownWithin(code, 60)} is not a Boolean: it is {Blame.Describe(value)}",
            at, $"this is {Blame.Describe(value)}", value is not (List or ConsSequence or LazySeq or VectorValue or MapValue or SetValue), code, form);
    }

    // Where `nil` is false, what is asked is whether there is a value, and otherwise whether there are items.
    private static EvalException NotBoolean(
        string message, SourcePosition at, string label, bool nil, SExprBase code, List form) => new(message, at)
    {
        Explain = _ =>
        {
            // ?? in place of or changes what a test among the operands means, so it is for values only.
            var first = form.First is Symbol { Name: "or" } && !form.Rest.Any(IsTest);
            SExprBase meant = first ? new List([new Symbol("??"), .. form.Rest])
                : nil ? new List([new Symbol("some?"), code])
                : new List([new Symbol("not"), new List([new Symbol("empty?"), code])]);
            var shown = Blame.ShownWithin(meant, 60);
            var fix = first
                ? FixEdits.Rewrite(form.Position, form, meant, "Use ??", Confidence.Suggestion)
                : FixEdits.Rewrite(at, code, meant, $"Write {shown}", Confidence.Suggestion);
            return new Diagnostic("Condition is not a Boolean")
            {
                Primary = new Label(default, label),
                Hint = first ? $"To take the first value that is not nil, write {shown}."
                    : nil ? $"To ask whether there is a value, write {shown}."
                    : $"To ask whether it has items, write {shown}.",
                Fixes = fix is null ? [] : [fix]
            };
        }
    };

    private static bool IsTest(SExprBase code) =>
        code is BooleanValue
        || code is List { IsEmpty: false, First: Symbol { Name: var name } }
        && (name.EndsWith('?') && name != "??" || name is "=" or "/=" or "!=" or "not=" or "equals" or "<" or "<=" or ">" or ">="
            or "and" or "or" or "not");

    private static EvalException NotAnswer(SExprBase value, string function, SourcePosition at)
    {
        var message = $"{function}: the function must give a Boolean, but gave {Blame.ShownWithin(value, 60)}";
        return new EvalException(message, at)
        {
            Explain = _ => new Diagnostic("Condition is not a Boolean")
            {
                Primary = new Label(default, $"the function given to {function} gave {Blame.Describe(value)}"),
                Text = message,
                Hint = "To ask whether there is a value, end the function with (some? value)."
            }
        };
    }

    /// <summary>The error of a condition of a type none of whose values is a Boolean.</summary>
    internal static EvalException NotConditionType(SExprBase code, List form, DeclaredParameter declared)
    {
        var at = code.Position.IsKnown ? code.Position : form.Position;
        // What was worked out, rather than declared, says why.
        var said = declared.Why is null ? "declared " + declared.Written : Inference.Article(declared.Written);
        return NotBoolean($"the condition {Blame.ShownWithin(code, 60)} is not a Boolean: it is {said}",
            at, $"this is {said}", nil: true, code, form);
    }

    // The functions that are called for what they do, and whose result is not to be used.
    private static readonly HashSet<string> GivingNothing = new(StringComparer.Ordinal) { "print", "println", "printf" };

    internal static bool GivesNothing(SExprBase code) =>
        code is List { IsEmpty: false, First: Symbol head } && GivingNothing.Contains(head.Name);

    // Whether the code calls one of the core functions that are named here, and not another of the same name.
    internal bool CallsForNothing(SExprBase code, Environment env) =>
        GivesNothing(code) && ((List)code).First is Symbol head && !HidesBuiltIn(head.Name, env);

    internal static EvalException NoResult(SExprBase code)
    {
        var name = ((Symbol)((List)code).First).Name;
        var message = $"{name} gives no result to use";
        return new EvalException(message, code.Position)
        {
            Explain = _ => new Diagnostic("No result to use")
            {
                Primary = new Label(default, message),
                Hint = $"Call {name} on its own, and bind the value that it writes if you need that."
            }
        };
    }
}
