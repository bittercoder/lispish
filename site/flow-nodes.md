# Flow node kinds and options

Every node of a [flow graph](flow-spec.md) has a *kind*, which sets how many inputs and outputs it has. Each kind has a
`flow/` function that returns a descriptor.

```lisp
(define (describe d) (list (get d :kind) (get d :op) (get d :opts)))

(describe (flow/batch 100))
;=> (:stage :batch {:size 100})
(describe (flow/map inc :parallel 4))
;=> (:stage :map {:parallel 4})
```

## The kinds

| Kind | Inputs | Outputs | Function |
|---|---|---|---|
| `:source` | 0 | one | `flow/source` |
| `:stage` | 1 | one, or none for `each` | `flow/map` and the other [stages](#stages) |
| `:split` | 1 | one for each port | `flow/split` |
| `:merge` | 1 or more | one | `flow/merge` |
| `:mult` | 1 | a copy for each reader | `flow/mult` |
| `:pub` | 1 | one for each topic read | `flow/pub` |
| `:sink` | 1 | none | `flow/sink` |
| `:subflow` | the graph's `:inputs` | the graph's `:outputs` | `flow/subflow` |

A node with the wrong number of inputs is an [error](flow-validation.md). Only a `merge` or a subflow reads several
edges.

### Stages

A stage runs the matching [channel stage](channel-stages.md).

| Call | For each item |
|---|---|
| `(flow/map f)` | emits `(f item)`. A `nil` result emits nothing |
| `(flow/filter pred)` | passes it if `pred` is true |
| `(flow/mapcat f)` | emits the items of `(f item)` in order |
| `(flow/batch n)` | collects vectors of `n`. The rest go out when the input closes |
| `(flow/distinct)` | passes it the first time. `:by key-fn` compares keys |
| `(flow/each f)` | calls `f` and emits nothing, so it ends a branch |

A function can return a task, which the stage awaits. `distinct` remembers every key, so use it on bounded streams.
`(flow/batch n :timeout ms)` also emits a partial batch `ms` after the batch's first item.

`(flow/stages)` returns the table of operations, and `(flow/stage op)` one entry. The `defstage` macro adds an entry and
defines its `flow/` function.

## Sources and sinks

`(flow/source x)` reads a channel, a sequence, a function of no arguments, a `ChannelReader` or an `IAsyncEnumerable`. A
`nil` item ends the source. The flow leaves a source channel open unless you give `:close-source true`.

`(flow/sink x)` puts each item on `x` if it's a channel, and otherwise calls `x`. The flow leaves a sink channel open
unless you give `:close-sink true`.

A `sink` with a function runs like an `each` stage. Use `sink` for where data leaves the flow, and `each` for a step that
emits nothing.

## Routing

`(flow/split classify :ports #(:a :b))` sends each item to the port that `(classify item)` returns. `:ports` is required,
and every port must be read. A result that isn't a port is a node failure.

`(flow/merge)` emits the items of its inputs as they arrive, and ends when all of them have ended. A merge of one input
is a warning.

`(flow/mult)` copies every item to every reader. A slow reader holds back the others, unless its edge uses `:slide` or
`:drop`.

`(flow/pub key-fn)` sends each item to the readers of the topic `(key-fn item)`. The topics are those that edges read, as
in `#(id :topic)`. An item with no reader goes to `#(id :other)`, or is dropped and counted.

A pub may declare `:ports`. A topic outside them is then an error, and a declared topic that nothing reads is a warning.

## Node options

An option goes in the descriptor, as in `(flow/map f :retry 2)`. An option that a node doesn't take is an error when the
graph is checked.

| Option | Value | Nodes |
|---|---|---|
| `:parallel` | workers, 1 by default | map, filter, mapcat, each, sink |
| `:ordered` | keep input order, `true` by default | map, filter, mapcat |
| `:buffer` | size of the output buffer | all but sink and subflow |
| `:overflow` | `:block`, `:slide` or `:drop` | source, map, filter, mapcat, batch, distinct, split, merge, mult, pub |
| `:drop-if` | a predicate. Matching items are dropped first | map, filter, mapcat, each, split |
| `:retry`, `:backoff` | [retries](flow-runtime.md#policies) | map, filter, mapcat, each, split, sink |
| `:on-error` | `:fail-flow`, `:skip` or `:dead-letter` | the stages, split, sink |
| `:close-source`, `:close-sink` | close the channel, `false` by default | source, sink |
| `:label`, `:doc` | text for people | all |

`each` also accepts `:buffer`, which does nothing as it has no output. `:id` names a step of a `pipeline`.

A graph's `:defaults` can set `:buffer`, `:overflow`, `:on-error`, `:dead-letter`, `:parallel` and `:ordered`.
`flow/default-options` holds what applies otherwise: a buffer of 16, `:block`, `:fail-flow`, 1 worker and ordered output.
To change these, use `:defaults`. Defining or `set!`ting `flow/default-options` in your program
[doesn't change what flows use](names.md#names-the-language-already-has).
A `ch/` stage differs in one way: its output buffer is 0 by default.

`(flow/options)` returns every option with a description of its values.

## Subflows

`(flow/subflow graph)` embeds a graph as a node. The inner graph names its open ends with `(:inputs {port id})` and
`(:outputs {port id})`.

```lisp
(flow enrichment
  (:inputs  {:in lookup})
  (:outputs {:out clean})
  (lookup (flow/map inc))
  (clean  (flow/map dec) :in lookup))

(flow with-enrichment
  (numbers (flow/source (list 1 2 3)))
  (enrich  (flow/subflow enrichment) :in numbers)
  (show    (flow/sink println) :in enrich))

(get (flow/inline with-enrichment) :order)
;=> #(numbers enrich/lookup enrich/clean show)
```

A node named in `:inputs` has one input fewer than its kind takes, so it can't be a source. A graph with open ends can't
be started on its own.

With one input port, an edge can name just the subflow. With several, write `(id :into :port)`. Read one of several
outputs as `#(id :port)`.

`flow/start` replaces each subflow with its nodes, named `outer/inner`. The inner graph's own `:defaults` and policies
still apply to them. Subflows can contain subflows.
