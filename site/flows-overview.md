# Channels and flows

Lispish has channels for tasks to talk through, stages that run the common shapes of a pipeline on channels, and flows,
which write a pipeline down as data so that it can be checked, drawn, watched, tested and debugged. This page is the
way through them, in the order to read them.

If you would rather see it done first, [the tutorial](flows-tutorial.md) builds an order pipeline with channels, then
stages, then a flow, and runs, draws, watches, tests, debugs and measures it.

## Reading order

1. [Channels](channels.md): `chan`, `<!` and `>!`, buffers, closing, `select` and `alts`, and channels between
   processes.
2. [Channel stages](channel-stages.md): the `ch/` functions, which give a channel for each step of a `->>` chain, with
   parallel workers, retries and batches.
3. [Mult and pub](channel-broadcast.md): copying one channel to many takers, or to the takers of a topic.
4. [Channels and .NET](channels-dotnet.md): `System.Threading.Channels` readers and writers, `IAsyncEnumerable` and
   cancellation tokens, both ways.
5. [Flows and pipelines](flows.md): the `flow` and `pipeline` forms, checking, transforming a graph, running it and
   watching it.
6. [Drawing a flow](flow-render.md): ASCII, Mermaid, Graphviz and SVG, for a graph and for a running flow.
7. [Flow metrics](flow-metrics.md): the counters, gauges and durations that a running flow reports to .NET.
8. [Showing more than text](visuals.md): how a diagram or an image is shown where the output can draw it, in these
   pages, the playground and a terminal.
9. [The specification, as built](flow-spec.md): the graph value, every node kind, the policy, validation, the
   lifecycle, inspection and the renderers, as a reference.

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
