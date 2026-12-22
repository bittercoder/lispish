# The flow graph

A [flow graph](flows.md) is an immutable map that describes nodes and the edges between them. The `flow` and `pipeline`
forms build it, `flow/start` runs it, and drawing, checking and changing read it.

```lisp
(flow doubles
  (numbers (flow/source (list 1 2 3)))
  (double  (flow/map (lambda (x) (* x 2))) :in numbers)
  (show    (flow/sink println) :in double))

(get doubles :name)
;=> doubles
(get doubles :order)
;=> #(numbers double show)
```

The other reference pages cover [node kinds](flow-nodes.md), [checking](flow-validation.md),
[transforms](flow-transforms.md), [running](flow-runtime.md), [snapshots](flow-snapshots.md) and
[drawing formats](flow-formats.md).

## The graph value

`(flow/graph name option...)` makes an empty graph, and `(flow/append-node graph id node)` adds a node last. Neither
checks the whole graph, so you can build an unfinished one.

```lisp
(define g (flow/graph 'demo :defaults {:buffer 4}))

(get g :name)
;=> demo
(get g :order)
;=> #()
(get g :defaults)
;=> {:buffer 4}
```

| Key | Holds |
|---|---|
| `:name` | the flow's name |
| `:order` | a vector of node ids, in the order they were added |
| `:nodes` | a map from node id to node |
| `:defaults` | the [options](flow-nodes.md#node-options) for the whole graph |
| `:policies` | [failure rules](flow-runtime.md#policies) for several nodes |
| `:inputs`, `:outputs` | the open ends of a [subflow](flow-nodes.md#subflows) |
| `:doc` | the docstring, if there is one |

A map has no fixed order, so drawings, diffs and snapshots follow `:order`.

## Nodes

`(flow/node descriptor refs info)` completes a node from a *descriptor*, such as `(flow/map f)`, and a list of input
references. `info` is an optional map with `:id`, `:label`, `:doc`, `:loc` and `:form`.

```lisp
(define node (flow/node (flow/map inc :parallel 2) '(numbers) {:id 'double}))

(list (get node :kind) (get node :op) (get node :label))
;=> (:stage :map "double")
(get node :opts)
;=> {:parallel 2}
```

| Key | Holds |
|---|---|
| `:kind` | the [node kind](flow-nodes.md) |
| `:op` | the operation of a stage, such as `:map` |
| `:in` | a vector of edges into the node |
| `:fn` | the function, or what a source reads or a sink writes to |
| `:graph` | the graph inside a subflow |
| `:ports` | the ports of a split or pub |
| `:opts` | the other options |
| `:label`, `:doc` | text for people. The label is the id unless you give one |
| `:loc`, `:form` | where the node was written, and its source form |

The node has no id of its own: the id is its key in `:nodes`. `:fn` holds the function itself, so two graphs are `=` only
if they hold the same function objects.

`:loc` is `"file:line"` for a node from a `flow` or `pipeline` form, and missing for one added by a function. `:form`
spells `ch/` stages as `flow/`.

## Edges

An edge is stored on the node that reads it, in `:in`. `(flow/ref x)` turns an *input reference* into an edge map.

```lisp
(define edge (flow/ref '(#(route :urgent) :buffer 10 :slide)))

(list (get edge :from) (get edge :port) (get edge :buffer) (get edge :overflow))
;=> (route :urgent 10 :slide)
```

| Written | Meaning |
|---|---|
| `id` | the output of `id` |
| `#(id :port)` | one port of a split, pub or subflow |
| `(id :buffer 10)` | a buffer of 10. A full buffer holds the producer back |
| `(id :buffer 10 :slide)` | a full buffer drops its oldest item |
| `(id :buffer 10 :drop)` | a full buffer drops the new item |
| `(id :into :port)` | feeds the input port `:port` of a subflow |

A list can hold a port, as in `(#(id :port) :buffer 10)`. `:block`, `:slide` and `:drop` must follow `:buffer n`, and the
last two need a size of at least 1. A malformed reference throws `FlowInvalid`.

An edge map has the keys `:from`, `:port`, `:into`, `:buffer` and `:overflow`. Unused ones are `nil`.

## Node ids

A node id is a symbol, unique in its graph. It can't be `defaults`, `on-error` or `flow`, which begin clauses of the
`flow` form. It can't contain `/`, which separates the ids of a subflow's nodes.

A `pipeline` [makes up its ids](flows.md#node-ids) from function names. A qualified name such as `ns/f` gives `f`, and
`.Trim` gives `Trim`. Explicit `:id` options are reserved before any id is made up.
