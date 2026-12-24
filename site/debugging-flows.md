# Debugging flows

The [debugger](debugging.md) shows each running [flow](flows.md), and can stop when an item enters one of its nodes.

```lisp
(flow orders
  (source (flow/source (range 1 6)))
  (double (flow/map (lambda (n) (* n 2))) :in source)   ; a breakpoint here stops for each item
  (store (flow/sink println) :in double))

(await (flow/wait (flow/start orders)))
;out> 2
;out> 4
;out> 6
;out> 8
;out> 10
```

VS Code also draws the flow as it runs, in the [live flows panel](live-flows.md).

## The Flows scope

When the program has started a flow, a *Flows* scope appears beside *Locals*. It lists running flows and the newest 16
that have ended, each named like `orders (running)`. Open one for its id, status, nodes and edges. A stuck flow also has
`why-stuck`.

A node reads `blocked-on-put · 2/2 workers · in 301 out 297`. An edge reads `50/50 ▲4 waiting`: depth over capacity,
then `▲` for waiting puts and `▼` for waiting takes. Open either for the details. The values are taken when you open
the scope, and refreshed when you step or continue.

A node runs as tasks and has no thread of its own, so it doesn't appear in the thread list.

## Breakpoints in flows

A node breakpoint stops when an item **enters** the node, before the node's function runs. You can set one two ways.

- **On the line of the node's clause** in a `flow` form, or a step of a `pipeline`. A breakpoint on another line in the
  node's function is an ordinary line breakpoint.
- **By name**, as a function breakpoint `flow:<flow>/<node>`, such as `flow:orders/double`. Either part can be `*`. The
  flow name is the `:name` given to `flow/start`, or else the graph's name.

Add `!error` to a name, as in `flow:orders/double!error`, to stop when the node's function fails on an item.
`breakOnFlowError` does this for every node.

A *condition* is an expression with the item bound to `item`, such as `(> item 3)`. A *hit count* picks which of the
matching items stop: `3`, `>=3`, `>3`, `<3`, `<=3` or `%3` (every third). A condition that throws, or a hit count
that isn't one of these, stops once and says why.

The top frame is `flow <name>/<node>`, at the node's line. Its locals are `item`, `attempt`, `node`, `flow` and `stats`.
For a failure they are `item`, `attempt`, `node`, `flow`, `error` and `message`. *Step in* goes into the node's
function.

## Stepping items

You can move one item at a time through a **paused** flow with the
[`lispish/flowStep` request](tool-protocol.md#stepping-items). Stepping holds every item just before the node it's about
to enter, and at a source before the item is put on its channel. Resuming, draining or stopping the flow ends the
stepping.

A step moves one item: the one furthest along the graph, then the one that arrived first. In `node` mode it runs one
node and waits at the next. In `item` mode it runs on to the end of its path.

With `:parallel` stages, a step admits one item and the other workers wait. `:ordered` results keep their order.
Nodes without a function of yours, such as merge and batch, hold nothing.

## While the program is stopped

A stop doesn't freeze the flow. The thread that hit the breakpoint waits, and other nodes and workers keep going until
their channels fill. Flows inside a [process](debugging-processes.md) wait when a process is stopped.

You can still inspect and control flows while stopped. A status change such as pause happens at once, though a stop or
drain finishes only when the workers have run.
