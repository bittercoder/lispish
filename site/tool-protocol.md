# Requests for tools

The [language server](editor-setup.md) and the [debug adapter](debugging.md) add their own requests for tools that draw
and control [flows](flows.md). This page is for tool authors. In these messages keywords are strings, `nil` is `null`
and names are camelCase.

## The flow graph request

The language server answers `lispish/flowGraph` from the text alone, without running anything. Its parameters are the
`textDocument` and which form: a `position` inside it, or an `index` among the file's `flow` and `pipeline` forms (0 by
default). Add a `name` to pick the form of that name nearest the index.

The answer is `null` when there's no such form, and otherwise:

```text
{ name, kind: "flow" | "pipeline", index, range, nameRange,
  nodes: [{ id, kind, op, label, detail, range, idRange, in: [ids] }],
  edges: [{ from, to, port, into, buffer, overflow, label, range }],
  problems: [{ code, message, severity, range }],
  mermaid: "flowchart LR ...",
  mermaidIds: { id: mermaid-id } }
```

`mermaid` is the text that `flow/->mermaid` returns for the flow, and `mermaidIds` says which Mermaid node draws each
id. The server also publishes the problems as diagnostics, with codes such as `flow-unbound-input`.

## Debug adapter requests

These work on the running program's flows, including while it's stopped.

| Request | Arguments | Answer |
| --- | --- | --- |
| `lispish/flows` | none | `{ flows: [{ id, name, status, nodes, diagnosis }] }` |
| `lispish/flowGraph` | `{ id }` | `{ id, name, mermaid, mermaidIds, nodes: [{ id, kind, label, loc }] }` |
| `lispish/flowControl` | `{ id, action }` | `{ id, status, requested }` |

In `lispish/flows`, `nodes` is a count and `diagnosis` is `{ bottleneck, reason }` or `null`. The graph's Mermaid shows
the state of each node, and `loc` is `"file:line"` or `null`. An `action` is `pause`, `resume`, `drain` or `stop`. A stop
or drain may still report the old status.

An unknown id or action is an error response.

## The flow state event

The adapter sends `lispish/flowState` as a flow changes. It samples every flow each `flowStateIntervalMs` (250 by
default) and sends a flow only when something other than the time and rates has changed. A flow that ends gets one last
event with `final: true` and its end status, `completed`, `stopped` or `failed`.

The body is a [snapshot](flow-snapshots.md) without the graph:

- `id`, `name`, `status`, `order`, `diagnosis`, `final`, and `at` in milliseconds since the Unix epoch.
- `nodes`, keyed by node id: `kind`, `op`, `state`, `workers` as `[busy, total]`, `in`, `out`, `dropped`, `errors`,
  `lastError` and `rate` as `{ in, out }`. The `item` of a `lastError` has its strings cut at 300 characters.
- `edges`: `from`, `to`, `port`, `into`, `buffer`, `overflow`, `depth`, `cap`, `pendingPuts`, `pendingTakes`, `closed`,
  `error`, `in`, `out` and `dropped`.

A flow that starts and ends between two samples gets only the final event, unless more than 16 have ended since.

## Stepping items

| Message | Body |
| --- | --- |
| `lispish/flowStep` request | `{ id, mode }`, with mode `node` or `item` |
| Its response | `{ id, mode }`, at once |
| `lispish/flowStepped` event | `{ id, from, node, ended, itemSummary, path }` |

The request is an error if the flow isn't paused or a step is already under way. The first step lifts the pause and
starts [stepping](debugging-flows.md#stepping-items).

In the event, `from` is the last node the item went through and `node` is where it waits. At the end of its path `node`
is `null` and `ended` is `true`. `itemSummary` is cut at 120 characters and `path` lists the nodes. A step that sees no
next arrival within 150 milliseconds ends.

## From another VS Code extension

The Lispish extension's `activate` returns `flows`, so another extension can build its own view:

- `flows.onFlowState(listener)` calls `listener({ session, state })` with each flow state event.
- `flows.onSessionEnded(listener)` calls `listener(session)` when a session ends.
- `flows.request(session, command, args)` sends one of the requests above.
