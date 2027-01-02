namespace Lispish;

public sealed partial class Evaluator
{
    // The function that recur calls: the nearest one that the scope is inside. A rest parameter is given the sequence
    // itself, as in Clojure, so the target takes it as one more argument.
    internal static ClosureValue RecurTarget(Environment env, List form)
    {
        for (var scope = env; scope is not null; scope = scope.Parent)
        {
            if (scope.Closure is { IsHelper: false } found)
            {
                // What the function passes to itself is not what its caller passed it.
                var closure = found.Held.Value is null ? found : found with { Held = default };
                return !closure.IsVariadic ? closure
                    : closure with { IsVariadic = false, Types = closure.Types is { } types ? RestAsSequence(types, closure.RestIndex) : null };
            }

            if (scope.EndsRecur) throw RecurInTransaction(form.Position);
        }

        throw new EvalException("recur: there is no function or loop to go round again", form.Position)
        {
            Explain = _ => new Diagnostic("recur outside a function")
            {
                Primary = new Label(default, "this is not inside a function or a loop"),
                Hint = "Write recur in the body of a loop, fn or defn, as in (loop [i 0] (when (< i 3) (recur (inc i))))."
            }
        };
    }

    private static EvalException RecurInTransaction(SourcePosition at) =>
        Wrong("recur: cannot go round again from inside a transaction", at, "recur inside a transaction",
            "this would leave the transaction",
            "Put the loop inside the dosync or dosync-async, or that form inside the loop's body.");

    // Set where recur is met in code being looked at for an await, as the answer then depends on the function that the
    // code is in, and a cached one has to be kept apart by that.
    [ThreadStatic] private static bool _metRecur;

    // Set while looking at the body of a function that is still to be made, where recur will not mean the function
    // around it.
    [ThreadStatic] private static bool _inNewFunction;

    // recur in an async function calls it again, so has to be waited for as an await is.
    private static bool RecurWaits(Environment env)
    {
        if (_inNewFunction) return false;
        for (var scope = env; scope is not null; scope = scope.Parent)
            if (scope.Closure is { IsHelper: false } closure)
                return closure.IsAsync;
        return false;
    }

    // (%loop-awaits? code) is awaits? for what is to be the body of a loop.
    private BooleanValue EvalLoopAwaits(IReadOnlyList<SExprBase> args)
    {
        var outer = _inNewFunction;
        _inNewFunction = true;
        try
        {
            return EvalAwaits(args);
        }
        finally
        {
            _inNewFunction = outer;
        }
    }
}
