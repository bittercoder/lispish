using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>A form that is written with a type, which is not evaluated, and one more part.</summary>
internal abstract class TypeQuestionForm(string name, string signature, string doc, string other, string example)
    : BuiltInForm(name)
{
    private readonly string _name = name;

    protected override Evaluator.SpecialForm Describe() => new(signature, doc, TypeParts)
    {
        CheckStatically = (context, form) => Require(form, context.WrittenIn),
        Example = example,
        Parts = [P.NameOrValue("type"), Second(other)],
        Arity = new(2, 2, $"type and {other}")
    };

    // The parts that are written as types.
    protected virtual string[] TypeParts => ["type"];

    protected virtual FormPart Second(string written) => P.Value(written);

    protected void Require(List form, Environment env)
    {
        if (form.Count != 3) throw Evaluator.BadForm($"{_name} expects {signature}", form, env, null, null);
    }
}

/// <summary>(expect type value) gives the value if it is of the type, and fails saying what is not if it is not.</summary>
internal sealed class ExpectForm() : TypeQuestionForm("expect", "(expect type value)",
    "Gives the value if it is of the type, and otherwise fails, naming the item or key that does not fit. The items of a lazy sequence are checked as they are used.",
    "value", "(expect (List Integer) (list 1 2 3))")
{
    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list, context.WrittenIn);
        return Step.Value(context.Expect(list[1], list[2]));
    }
}

/// <summary>(matches? type value) is true if the value is of the type.</summary>
internal sealed class MatchesForm() : TypeQuestionForm("matches?", "(matches? type value)",
    "True if the value is of the type. In the code that runs only where it is, a name given as the value is known to be of the type. What a lazy sequence has yet to make is not looked at.",
    "value", "(matches? (List Integer) (list 1 2 3))")
{
    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list, context.WrittenIn);
        return Step.Value(context.Matches(list[1], list[2]) ? BooleanValue.True : BooleanValue.False);
    }
}

/// <summary>(explain type value) lists what in the value does not fit the type.</summary>
internal sealed class ExplainForm() : TypeQuestionForm("explain", "(explain type value)",
    "Lists what in the value does not fit the type, as dictionaries of :at, :expected, :got and :type, or :missing for a key that is not there, with :meant where something is spelled nearly right. A value that fits gives an empty list.",
    "value", "(explain (List Integer) (list 1 \"two\" 3))")
{
    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list, context.WrittenIn);
        return Step.Value(context.Explain(list[1], list[2]));
    }
}

/// <summary>(fits? type other) is true if every value of the first type may be used as the second.</summary>
internal sealed class FitsForm() : TypeQuestionForm("fits?", "(fits? type other)",
    "True if every value of the first type may be used where the second is asked for.",
    "other", "(fits? Integer Number)")
{
    protected override string[] TypeParts => ["type", "other"];

    protected override FormPart Second(string written) => P.NameOrValue(written);

    public override Step Evaluate(EvalContext context, List list)
    {
        Require(list, context.WrittenIn);
        return Step.Value(context.FitsType(list[1], list[2]) ? BooleanValue.True : BooleanValue.False);
    }
}
