namespace Lispish;

public sealed partial class Evaluator
{
    // What the queues of lispish.stm are made of.
    private void DefineQueues()
    {
        _core.Define("%Queue", new TypeAliasValue("%Queue", new NamedType(QueueValue.TypeName), null));
        // The type of item is that of the parameter of the function that is given, where one is. The test of a where is
        // run in that function's scope.
        DefineBuiltin("%queue", args => args[2] is ClosureValue { Types.Each: [{ Type: var item }] } witness
            // The scope is kept only for a test, as it holds on to all that is bound where the queue is made.
            ? new QueueValue((TRefCell)args[0], args[1], item, RunsNoTest(NilValue.Instance, item) ? null : witness.Environment)
            : new QueueValue((TRefCell)args[0], args[1], TypeExpr.Any));
        DefineBuiltin("%queue?", args => Boolean(args[0] is QueueValue));
        DefineBuiltin("%queue-items", args => ((QueueValue)args[0]).Items);
        DefineBuiltin("%queue-limit", args => ((QueueValue)args[0]).Limit);
        DefineBuiltin("%queue-item-type", args => new StringValue(((QueueValue)args[0]).Item.ToString()!));
        DefineBuiltin("%queue-admits?", (IReadOnlyList<SExprBase> args, SourcePosition at) =>
        {
            var queue = (QueueValue)args[0];
            return Boolean(Fits(args[1], queue.Item, queue.Scope ?? _global, at));
        });
    }
}
