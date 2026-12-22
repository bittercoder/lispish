# Flow drawing formats

This page gives the exact rules of the text that [drawing a flow](flow-render.md) produces, for tools that read or patch
it. Every renderer is a pure function of the graph or [snapshot](flow-snapshots.md), so equal data gives equal text. No
text ends with a newline.

```lisp
(flow pair
  (xs (flow/source (list 1 2)))
  (zs (flow/sink println) :in xs))

(println (flow/->ascii pair))
;out> xs (source) --> zs (sink)
```

## What every format draws

Nodes come in `:order`. Edges are grouped by the node that reads them.

Each node has its label and a line saying what it is. That's `source`, `merge`, `mult`, `pub`, `sink`, `subflow`, `split
:a :b`, or a stage's operation. A stage adds `x4` for 4 workers, and a batch adds its size.

An edge is labelled with its port and its own buffer: `buf 10`, `slide 10`, `drop 5` or `block 3`. A snapshot adds how
full it is, `3/64`, or `3/*` without a limit.

A [subflow](flow-nodes.md#subflows) is drawn as a box around its inner nodes. An edge into it goes to the node of its
input port, and an edge out of it starts at the node of its output port.

## ASCII

A graph is one line if it's a single chain: one start, and at most one edge into and out of each node. Edge labels and
occupancy are written `--[label](3/16)-->`.

Any other graph is a block for each node, after the nodes that feed it. Each edge out is an indented line: `--> id` or
`[:port] --> id`. A buffer follows in `[...]` and an occupancy in `(...)`.

A snapshot adds `[state busy/total in=n out=n]` to each node. Nodes inside a subflow are named `outer/inner`. A graph
with no nodes is an empty string.

## Mermaid

The text starts `flowchart LR`. A node's id is `n_` followed by its id, with these replacements:

| Character | Becomes |
|---|---|
| `-`, `.` | `_` |
| `?`, `!`, `*` | `_q`, `_x`, `_s` |
| `>`, `<` | `_to`, `_from` |
| `/` | `__` |
| any other that isn't an ASCII letter or digit | `_` |

Ids that come out the same get `_2`, `_3` and so on, in node order. `flow/mermaid-id` converts one id, and
`flow/mermaid-ids` returns the map for a graph.

```lisp
(flow/mermaid-id 'valid?)
;=> "n_valid_q"
(flow/mermaid-id 'a->b)
;=> "n_a__tob"
```

A source is a stadium, a stage a box, a split or pub a diamond, a merge a circle, a mult a hexagon and a sink a box with
double sides. Text is escaped with Mermaid's entity codes.

A snapshot adds a class to each node: `idle`, `running`, `blocked`, `failed` or `done`. Its key is a `subgraph zkey`
beside a `subgraph zflow` that holds the flow.

The text always ends with the five `classDef` lines for those classes, so a UI can change a node's class.

## Graphviz

The text is a `digraph` named after the flow, with `rankdir=LR`. A source is an `ellipse`, a stage a `box`, a split or
pub a `diamond`, a merge a `circle`, a mult a `hexagon` and a sink a `box3d`.

A subflow is a `subgraph "cluster_id"`. A snapshot fills each node with the color of its state and adds a
`cluster_key`. A node's whole docstring is its `tooltip`.

## SVG

The picture is a standalone SVG document with a `viewBox`, with no script or style sheet. Nodes are in layers from left
to right, by the longest path to them. An edge that closes a cycle bends back below.

A node has the shape of its kind and a badge such as `x4` when it runs in parallel. Its `<title>` holds the id and any
docstring. It has the Mermaid id, and the classes `node`, its kind and its state.

A snapshot colors each node and shows a bar of how full each bounded edge is, with the key in a row underneath. `:theme`
is `:light`, the default, or `:dark`. Another value throws.
