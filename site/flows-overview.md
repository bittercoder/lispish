# Flows

A flow writes a pipeline down as data, so that it can be checked, drawn, watched, tested and debugged. It builds on
[channels](channels.md) and the [stages](channel-stages.md) that run the common shapes of a pipeline on them: each node
of a flow is a stage, and each edge is a channel that the flow makes for you. A flow that is defined has run nothing and
has opened nothing, so it can be checked and changed before it is started. This page is the way through the pages about
them, in the order to read them.

If you would rather see it done first, [the tutorial](flows-tutorial.md) writes an order pipeline as a flow, and runs,
draws, watches, tests, debugs and measures it. It is the last page, as it draws on the others.

## Reading order

1. [Flows and pipelines](flows.md): the `flow` and `pipeline` forms, checking, transforming a graph, running it and
   watching it.
2. [Drawing a flow](flow-render.md): [Mermaid](https://mermaid.js.org) diagrams of a graph and of a running flow, and
   the other forms the same graph can take.
3. [Flow metrics](flow-metrics.md): the counters, gauges and durations that a running flow reports to .NET.
4. [The specification, as built](flow-spec.md): the graph value, every node kind, the policy, validation, the
   lifecycle, inspection and the renderers, as a reference.
5. [Tutorial: an order pipeline as a flow](flows-tutorial.md): the pipeline of the
   [channels tutorial](channels-tutorial.md) as a flow, from the first clause to the meter.

## Tools for flows

- **Debugging.** [Debugging flows](debugging.md#debugging-flows) shows a running flow in the Flows scope.
  [Breakpoints in flows](debugging.md#breakpoints-in-flows) stop at a node, with a condition on the item, and
  [stepping items](debugging.md#stepping-items) sends one item through at a time.
- **The editor.** [The live panel](editor-setup.md#watching-flows-live) draws a running flow and its state, and
  [Show graph](flows.md#in-the-editor) draws a `flow` form that has not been run.
- **The web host.** [The web host](web.md#watching-flows) serves a running flow's snapshots for a browser or a panel to watch.

## A flow in a minute

```lisp
(define (shout s) (.ToUpper s))

(flow greeting
  (names (flow/source (list "ann" "bob")))
  (loud  (flow/map shout) :in names)
  (show  (flow/sink println) :in loud))

(await (flow/run greeting))
;out> ANN
;out> BOB
;=> {}
```

A runnable program that is slow enough to watch is [`examples/flows/live-demo.lsp`](https://github.com/bittercoder/lispish/blob/main/examples/flows/live-demo.lsp).
