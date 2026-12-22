namespace Lispish;

// What flow-run.lsp tells the debugger: an item entering a node, a node failing, and a stepped item reaching a node. Each is
// a call that does nothing without a debugger, and a flow makes none of them but the first unless that says there is one.
public sealed partial class Evaluator
{
    private static string Text(SExprBase value) => value switch
    {
        StringValue s => s.Value,
        _ => Word(value),
    };

    private static string? NullableText(SExprBase value) => value is NilValue ? null : Text(value);

    private void DefineFlowDebug()
    {
        DefineBuiltin("flow/%debugging?", _ => Debugger is { FlowActive: true } ? BooleanValue.True : BooleanValue.False,
            signature: "", doc: "For flow-run: whether a debugger wants to be told of each item entering a node, which is the one check a node makes of an item when nothing is being debugged.");

        DefineBuiltin("flow/%debug-enter", args =>
        {
            if (args.Count != 5) throw new EvalException("flow/%debug-enter takes the name of a flow, a node id, its loc, the item and a function that gives the node's stats", default);
            var stats = args[4];
            Debugger?.FlowNodeEntered(Text(args[0]), Text(args[1]), NullableText(args[2]), args[3], () => Call(stats));
            return NilValue.Instance;
        },
            signature: "flow node loc item stats", doc: "For flow-run: tells the debugger that an item has entered a node, before its function runs, which stops there if a breakpoint says so. stats is a function that gives the node's counters, called only if it stops.");

        DefineBuiltin("flow/%debug-error", args =>
        {
            if (args.Count != 6 || args[5] is not IntValue attempt) throw new EvalException("flow/%debug-error takes the name of a flow, a node id, its loc, the item, the exception and the number of the attempt", default);
            Debugger?.FlowNodeFailed(Text(args[0]), Text(args[1]), NullableText(args[2]), args[3], args[4], attempt.Value,
                args[4] is DotNetObject { Value: Exception e } ? e.Message : args[4].ToSyntax());
            return NilValue.Instance;
        },
            signature: "flow node loc item error attempt", doc: "For flow-run: tells the debugger that a node's function failed on an item, which stops there if an error breakpoint says so.");

        DefineBuiltin("flow/%debug-stepping!", _ =>
        {
            if (Debugger is not { } debugger) return BooleanValue.False;
            debugger.EnableFlowStepping();
            return BooleanValue.True;
        },
            signature: "", doc: "For flow-run: makes the debugger want to be told of the items of flows that are stepped. False if there is no debugger.");

        DefineBuiltin("flow/%debug-stepped", args =>
        {
            if (args.Count != 5 || args[0] is not IntValue id || args[4] is not VectorValue path)
                throw new EvalException("flow/%debug-stepped takes the id of a flow, the node it came from, the node it is at, the item and the path as a vector", default);
            var item = args[3].ToSyntax();
            Debugger?.FlowHasStepped(new FlowStep(id.Value, NullableText(args[1]), NullableText(args[2]),
                item.Length <= 120 ? item : item[..120] + "…", [.. path.Items.Select(Text)]));
            return NilValue.Instance;
        },
            signature: "id from node item path", doc: "For flow-run: tells the debugger that the item being stepped through a flow has reached a node (nil if its path has ended).");
    }
}
