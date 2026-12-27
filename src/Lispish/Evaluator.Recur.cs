using System.Collections.Immutable;

namespace Lispish;

public sealed partial class Evaluator
{
    // The function that recur calls: the nearest one that the scope is inside. A rest parameter is given the sequence
    // itself, as in Clojure, so the target takes it as one more argument.
    internal static ClosureValue RecurTarget(Environment env, List form)
    {
        for (var scope = env; scope is not null; scope = scope.Parent)
            if (scope.Closure is { IsHelper: false } closure)
                return closure.IsVariadic ? closure with { IsVariadic = false } : closure;

        throw new EvalException("recur: there is no function or loop to go round again", form.Position)
        {
            Explain = _ => new Diagnostic("recur outside a function")
            {
                Primary = new Label(default, "this is not inside a function or a loop"),
                Hint = "Write recur in the body of a loop, fn or defn, as in (loop [i 0] (when (< i 3) (recur (inc i))))."
            }
        };
    }

    // An async function has to await its own call, which the engine then runs in place. recur is written out that way
    // when the function is made, except in the functions written inside it, which have a recur of their own.
    private static ClosureValue AwaitingRecur(ClosureValue closure)
    {
        var changed = false;
        var body = closure.Body.Select(code =>
        {
            var written = AwaitRecur(code);
            changed |= !ReferenceEquals(written, code);
            return written;
        }).ToImmutableArray();
        return changed ? closure with { Body = body } : closure;
    }

    private static SExprBase AwaitRecur(SExprBase code)
    {
        switch (code)
        {
            case List { IsEmpty: false, First: Symbol { Package: null, Name: var head } } list:
                if (head is "quote" or "quasiquote" or "fn" or "fn-async" or "lambda" or "async-lambda" or "defn"
                    or "defn-async" or "=>" or "loop" or "define" or "define-async" or "defmacro")
                    return code;
                if (head == "await" && list is { Count: 2 } && list[1] is List { IsEmpty: false, First: Symbol { Name: "recur" } } awaited)
                {
                    var inner = AwaitRecurItems(awaited);
                    return ReferenceEquals(inner, awaited) ? code : BindingList.Build([list.First, inner], list.Position);
                }

                var made = AwaitRecurItems(list);
                return head == "recur"
                    ? BindingList.Build([new Symbol("await") { Position = list.Position }, made], list.Position)
                    : made;
            case List list:
                return AwaitRecurItems(list);
            case VectorValue vector:
                var items = vector.Items.Select(AwaitRecur).ToImmutableArray();
                return items.Select((item, i) => ReferenceEquals(item, vector.Items[i])).All(same => same)
                    ? vector
                    : new VectorValue(items) { Position = vector.Position };
            default:
                return code;
        }
    }

    private static SExprBase AwaitRecurItems(List list)
    {
        var items = list.ToArray();
        var changed = false;
        for (var i = 0; i < items.Length; i++)
        {
            var written = AwaitRecur(items[i]);
            changed |= !ReferenceEquals(written, items[i]);
            items[i] = written;
        }

        return changed ? BindingList.Build(items, list.Position) : list;
    }
}
