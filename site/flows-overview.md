# Flows

A flow is a pipeline written down as data. You can check it, draw it, test it and watch it run.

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

Each clause is a *node*: a step in the pipeline, much like a [channel stage](channel-stages.md). `:in` names the nodes it
reads, and each of those connections is an *edge*. When the flow starts, it makes a [channel](channels.md) for each
edge.

Defining a flow starts nothing and opens nothing. That lets you check it and change it first.

## Pages

1. [Flows and pipelines](flows.md): the `flow` and `pipeline` forms.
2. [Running a flow](flows-running.md): sources, sinks, failures, pausing and stopping.
3. [Watching a running flow](flows-watching.md): snapshots, and finding what holds a flow up.
4. [Changing and testing flows](flows-changing.md): making a new graph from an old one.
5. [Drawing a flow](flow-render.md): [Mermaid](https://mermaid.js.org) diagrams and other formats.
6. [Flow metrics](flow-metrics.md): what a running flow reports to .NET.
7. [The specification](flow-spec.md): the graph value, every node kind and rule, for reference.
8. [Tutorial: an order pipeline as a flow](flows-tutorial.md): all of it on one example.

A runnable program that's slow enough to watch is
[`examples/flows/live-demo.lsp`](https://github.com/bittercoder/lispish/blob/main/examples/flows/live-demo.lsp).

## Tools

- [Debugging flows](debugging-flows.md): breakpoints on nodes, and stepping one item at a time.
- [Watching flows live](live-flows.md): the VS Code panel that draws a running flow.
- [Show graph](flows.md#in-the-editor): a drawing of a `flow` form, without running it.
- [The web host](web.md#watching-flows): snapshots of a running flow over HTTP.
