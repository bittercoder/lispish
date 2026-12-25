namespace Lispish.Extension.Tests;

/// <summary>
/// An awkward native form, written with the public surface alone:
/// <c>(for-range (name from to) [:by step] body... (until test) (then result...))</c>. It binds a name over a body
/// that it evaluates as often as it likes, has an option and two clauses, carries on with its last clause in tail
/// position, and refuses what it is given in its own words.
/// </summary>
public static class ForRange
{
    public static NativeForm Form { get; } = new()
    {
        Signature = "(for-range (name from to) [:by step] body... (until test) (then result...))",
        Doc = "Evaluates the body with name bound to each whole number from from up to, not including, to. "
            + "It stops early once the test of until is true, and gives the last result of then, or nil.",
        Example = "(for-range (i 0 10) (print i))",
        Parts =
        [
            FormPart.Group("range", FormPart.Binds("name"), FormPart.Value("from"), FormPart.Value("to")),
            FormPart.Option(":by", PartRole.Value),
            FormPart.Code("[body...]"),
            FormPart.Clause("until", FormPart.Code("test")),
            FormPart.Clause("then", FormPart.Code("result..."))
        ],
        Run = Run
    };

    private static Step Run(EvalContext context, FormCall call)
    {
        var range = call.Inside("range");
        var (from, to) = (Whole(range["from"]), Whole(range["to"]));
        var step = call.Find(":by") is { } by ? Whole(by) : 1;
        if (step == 0)
            throw call[":by"].Error("the step cannot be 0", "this is 0",
                "Give :by a step that moves toward the end, such as 1 or -1.");

        var name = range["name"];
        var body = call.All("body");
        var until = call.FindInside("until")?["test"];

        Int128 i = from;
        for (; step > 0 ? i < to : i > to; i += step)
        {
            // A scope for each time round, so that what is made in the body keeps the number it saw.
            var round = context.Child();
            round.Bind(name, new IntValue((long)i));
            if (until is not null && Evaluator.IsTruthy(round.Eval(until))) break;
            round.EvalBody(body);
        }

        if (call.FindInside("then") is not { } then) return Step.Value(NilValue.Instance);

        var after = context.Child();
        after.Bind(name, new IntValue((long)Int128.Clamp(i, long.MinValue, long.MaxValue)));
        return after.TailBody(then.All("result"));
    }

    private static long Whole(FormArgument argument) =>
        argument.Value is IntValue whole
            ? whole.Value
            : throw argument.Mismatch("Integer", "A range counts in whole numbers, as in (for-range (i 0 10) ...).");
}
