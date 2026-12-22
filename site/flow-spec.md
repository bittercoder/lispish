# Flow graphs: the specification

This page is the specification of Lispish flow graphs, the `flow` and `pipeline` forms, and the `ch` and `flow`
modules that build on channels, as they are built. Its examples are run and checked, and the blocks marked `no-run` are
shapes to read. The section [As built](#as-built) says how the lifecycle behaves where the design left a choice.
For a first read, [Flows and pipelines](flows.md) and the [tutorial](flows-tutorial.md) go gentler; the
[overview](flows-overview.md) lists all the pages.

The ideas, in a sentence each:

- A **flow** is a plain, immutable map describing nodes and the edges between them.
- Two surface forms, `flow` (named nodes, explicit wiring) and `pipeline` (a `->>` chain), build the same map.
- `flow/start` interprets the map onto [channels](async.md) and gives a running flow.
- Renderers, validation, transforms and live inspection only read the map, so each works for either form.

The words *must*, *should* and *may* are used as in RFC 2119.

## The graph value

A graph is a map with these keys. All are present in a graph that a library function returns. The function `(flow/graph name :defaults m ...)` makes an empty one, and `(flow/append-node graph id node)` adds a node last.

```text
{:name     orders-etl                 ; symbol
 :order    #(orders-queue parse-order) ; vector of node ids, the stable node order
 :nodes    {orders-queue {...} parse-order {...}}
 :defaults {:buffer 16 :on-error :fail-flow}
 :policies #()
 :inputs   {}                         ; open inputs, only for graphs used as subflows
 :outputs  {}}                        ; open outputs, only for graphs used as subflows
```

`:order` exists because a map does not promise an order. It lists every id in `:nodes` exactly once. It is the
definition order: clause order in `flow`, chain order in `pipeline`. `add-node` appends, `replace-node` keeps the
position, `remove-node` deletes. Everything that must be stable (rendering, tie breaks, diffs, snapshots) uses it.

A node id is a symbol. Ids are unique in a graph. An id may not be `defaults`, `on-error` or `flow`, which are the
heads of clauses in the `flow` form, and may not contain `/`, which is the separator in the ids of a subflow's
inner nodes.

### The node map

```text
{:kind  :stage                        ; one of the node kinds below
 :op    :map                          ; stage only: the stage operation
 :in    #({:from source-id :port nil :into nil :buffer nil :overflow nil})
 :fn    parse-order                   ; the function, predicate or channel the node runs on, if any
 :graph {...}                         ; subflow only: the embedded graph
 :ports #(:urgent :normal)             ; split, and pub when declared
 :label "parse-order"                 ; text for a person, defaults to the id as a string
 :loc   "orders.lsp:12"               ; where the node was written, "file:line", nil when unknown
 :opts  {:parallel 4 :ordered true}   ; options, see the vocabulary below
 :form  (ch/map parse-order :parallel 4)} ; the source form, for display and for diff
```

- `(flow/node descriptor refs info)` completes a descriptor into a node; `info` is a map of `:id`, `:label`, `:loc` and `:form`. A
  descriptor's `:label` and `:id` options are lifted out of `:opts` (the label into `:label`; `:id` is only for `pipeline`).
  A node has no id of its own: the id is its key in `:nodes`.
- `:kind` and `:in` are required. `:op` is required for `:stage`. All other keys may be absent, and absent means nil
  or empty.
- `:fn` is a function value, or for a source the channel, sequence or async function it reads, or for a sink the
  channel or function it writes to. A map holds the value itself, so a graph is data but may hold closures; two
  graphs are `=` only if their functions are the same objects (`diff` compares `:form` instead, see below).
- `:form` is the quoted form the user wrote, with `ch/` already read as `flow/` (see `pipeline`). It is the only part
  that tools show to people; nothing interprets it.
- `:loc` comes from the reader position of the node form. A node added by a function has `nil`.

### Input references and edges

Edges are stored on the consumer, in `:in`, in order. Each entry is a map with `:from` (a node id), `:port` (a
keyword or nil for the producer's single unnamed output), `:into` (a keyword or nil: the input port of a subflow that the edge feeds), `:buffer` (a non-negative integer or nil) and `:overflow`
(`:block`, `:slide`, `:drop`, or nil). All five keys are always present. `(flow/ref x)` gives the canonical edge map of an input reference. This canonical form is what validation, renderers and the interpreter read.
Writing the maps by hand is never needed, because `flow`, `add-node` and `connect` accept the *input reference*
sugar and normalise it (a reference that is none of these, or has an unknown option or a bad size, throws `FlowInvalid` with
the code `:bad-reference`):

| Written                         | Meaning                                                        |
|---------------------------------|----------------------------------------------------------------|
| `id`                            | the unnamed output of `id`                                     |
| `#(id :port)`                   | the output called `:port` of a split, pub or subflow node      |
| `(id :buffer 10)`               | as `id`, with a buffer of 10 that blocks the producer when full |
| `(id :buffer 10 :slide)`        | the buffer drops its oldest item when full                     |
| `(id :buffer 10 :drop)`         | the buffer drops the new item when full                        |
| `(#(id :port) :buffer 10 :slide)`| the same options on a port                                    |
| `(id :into :port)`              | feeds the input port `:port` of a subflow node (see subflow)   |

`:block`, `:slide` and `:drop` are the only overflow words, and they may follow `:buffer n` only; `:into` may come before or after. A buffer of 0 with
`:block` is a rendezvous. `:slide` and `:drop` with a size of 0 are an error. An edge buffer overrides the buffer of
its producer's `:buffer` option, which overrides `:defaults`.

Why the edge belongs to the consumer: the consumer already says what it reads, so adding a node never edits another
node, and `connect` is a change to one node.

## Node kinds

There are eight kinds. Each has a `flow/` function that gives a *descriptor*: a node map without `:in`, `:label` and
`:loc`. A positional argument goes to `:fn` (to `:graph` for a subflow) or, when it is not the function, among the `:opts` by name:
`(flow/batch 100)` is `{:kind :stage :op :batch :opts {:size 100}}`. The option `:ports` is lifted to the node's `:ports`. The `flow` and `pipeline` forms complete a descriptor into a node.

| Kind       | Inputs     | Outputs                     | Descriptor function         |
|------------|------------|-----------------------------|-----------------------------|
| `:source`  | 0          | one                         | `(flow/source x opts...)`   |
| `:stage`   | 1          | one, or none for `:each`    | `(flow/map f opts...)` etc. |
| `:split`   | 1          | one per declared port       | `(flow/split f :ports #(...) opts...)` |
| `:merge`   | 1 or more  | one                         | `(flow/merge opts...)`      |
| `:mult`    | 1          | one per consumer (copies)   | `(flow/mult opts...)`       |
| `:pub`     | 1          | one per topic that is read  | `(flow/pub key-fn opts...)` |
| `:sink`    | 1          | none                        | `(flow/sink x opts...)`     |
| `:subflow` | per `:inputs` of the inner graph | per `:outputs` | `(flow/subflow graph opts...)` |

A node with the wrong number of inputs is a validation error, not an implicit merge: only `:merge` reads several
edges. This keeps the picture honest, since a merge is drawn.

### source

`(flow/source x)` where `x` is one of

- a channel: items are taken from it. The flow does not close it, unless `:close-source true`;
- a sequence (lazy or not): items are pulled one at a time at the speed of the consumer;
- an async function of no arguments, called repeatedly, whose result is the next item, with `nil` ending the source.

Options: `:buffer`, `:close-source` (default false, ignored for sequences and functions which are always ended by
the flow).

### stage

`(flow/<op> args... opts...)`. The operations, with their positional arguments, are:

| Op        | Call                         | Meaning                                                           |
|-----------|------------------------------|-------------------------------------------------------------------|
| `:map`    | `(flow/map f)`               | one output item `(f item)` per input item                         |
| `:filter` | `(flow/filter pred)`         | passes items for which `pred` is truthy                           |
| `:mapcat` | `(flow/mapcat f)`            | `(f item)` is a sequence whose items are emitted in order         |
| `:batch`  | `(flow/batch n)`             | emits vectors of up to `n` items, and the rest when the input closes; `:timeout ms` emits a partial vector after `ms` without a new item |
| `:distinct` | `(flow/distinct)`          | passes an item the first time it is seen; `:by key-fn` compares `(key-fn item)`. Remembers every key, so use it on bounded streams |
| `:each`   | `(flow/each f)`              | calls `(f item)` for effect, emits nothing, so a stage of this op has no output and ends a branch |

A function result of `nil` from `:map` is an error, because `nil` is never a valid item. Use `:mapcat` returning
`()` or `:filter` to drop an item. Functions may be async (they may return a task); the stage waits for it.

Stage options (also in the shared vocabulary below): `:parallel`, `:ordered`, `:buffer`, `:drop-if`, `:retry`,
`:backoff`, `:on-error`. `:batch` has no `:parallel` (a batch is sequential by nature) and `:distinct` has none
either; asking for it is a validation error.

`:drop-if pred` runs before the operation: an item for which `pred` is truthy is counted as dropped and never reaches
`f`. It is the cheap form of a leading filter that should not appear as its own node.

### split

`(flow/split classify :ports #(:urgent :normal :spam))` sends each item to the port `(classify item)` returns.
`:ports` is required and lists the keywords the node offers; they are the only valid `#(id port)` references.
A classify result that is not a declared port is a node error, handled by the policy (it does not silently vanish).
Ports are drawn as labels on the edges. When one port's consumers are all finished, items for that port are dropped
and counted in `:dropped`; the split ends when all of its ports have ended.

### merge

`(flow/merge)` reads two or more inputs and emits items as they arrive. The order within one input is kept; there is
no order across inputs. It ends when all inputs have ended. With one input it is valid but pointless; validation
warns (see below).

### mult

`(flow/mult)` copies every item to every consumer. Each out edge is a *tap*: a consumer edge with its own buffer.
A slow tap holds back all taps, as in core.async, unless that tap's edge has `:slide` or `:drop`. A mult with no
consumer is a validation error, because its items would be lost silently.

### pub

`(flow/pub key-fn)` sends each item to the consumers of the topic `(key-fn item)`. Unlike a split, topics need not be
declared: the topics are exactly those that some edge refers to as `#(id topic)`, and each such edge is a
subscription; several edges may refer to one topic and then all receive a copy. An item whose topic has no
subscriber goes to `#(id :other)` if some edge reads that, and is otherwise dropped and counted in `:dropped`. A pub may
declare `:ports #(...)` to make a validation error of a misspelt topic. Use a split when the choice must be exhaustive,
and a pub when subscribers come and go (transforms add and remove subscriptions).

### sink

`(flow/sink x)` where `x` is a channel (items are put to it, and it is not closed unless `:close-sink true`) or a
function of one argument called for effect. Both end a branch; a function sink is the same as a stage with op `:each`
and exists to say clearly "this is where the data leaves". The distinction for tools: a `:sink` is a boundary with the
world outside the flow; an `:each` stage is a step of the flow that happens to emit nothing.

### subflow

`(flow/subflow graph)` embeds a graph as a node. The inner graph names its open ends:

```lisp no-run
(define enrichment
  (flow enrichment
    (:inputs  {:in  lookup})            ; port :in is the unbound input of node lookup
    (:outputs {:out normalise})         ; port :out is the output of node normalise
    (lookup (flow/map find-customer :parallel 8))
    (normalise (flow/map normalise-customer) :in lookup)))
```

The rules:

1. `:inputs` maps a port keyword to the id of an inner node with exactly one unbound input, that is, one fewer `:in` edge than its
   kind takes; that open input counts as the missing edge when arity is checked. (A source cannot be one.) A
   graph with `:inputs` or `:outputs` set is not startable by itself, but is valid and renderable.
2. The subflow node has the input ports of `:inputs` and output ports of `:outputs`. With exactly one input port, the
   outer edge may be written without a port (`id`); otherwise `(id :into :port)` names the input port, and `#(id :port)` the output port when it reads several.
3. Inner ids are visible outside as `outer-id/inner-id` (`orders/lookup`). Renderers draw a subflow as a cluster
   (`subgraph` in Mermaid and DOT). `inspect` reports the inner nodes with those ids.
4. `start` flattens subflows (renames with the prefix, joins the open ends); the interpreter never sees a subflow node.
   Defaults of the outer graph apply to the inner nodes unless the inner graph set its own `:defaults`, which win for
   its nodes.
5. A subflow may contain subflows. A graph is a value, so it cannot contain itself; a cycle is only ever made of edges. `validate`
   checks the inner graph of a subflow too, with its problems shown under the ids `outer/inner`, and finds cycles among the nodes
   of one graph, treating a subflow node as one node.

## The two surface forms

### flow

```lisp no-run
(flow triage
  (defaults :buffer 64 :on-error :skip)
  (tickets    (flow/source ticket-queue))
  (route      (flow/split classify :ports #(:urgent :normal :spam)) :in tickets)
  (enrich     (flow/map add-customer :parallel 4) :in #(route :normal))
  (all        (flow/merge) :in #(route :urgent) (enrich :buffer 10 :slide))
  (store      (flow/sink db-chan) :in all)
  (drop-spam  (flow/each log-spam) :in #(route :spam))
  (on-error enrich :retry 3 :backoff 200 :then :dead-letter))
```

`(flow name clause...)`, where a clause is one of

- `(defaults :key value ...)`, at most one;
- `(on-error id :retry n :backoff b :then action)`, any number, for node `id`;
- `(:inputs {port id})` and `(:outputs {port id})`, at most one each, the open ends of a graph used as a subflow;
- `(pipeline source step...)` or `(pipeline :in ref step...)`, a line of nodes whose ids are made as in `pipeline` below; the
  second form starts from an existing output;
- `(id descriptor-form [:in ref...])`, a node. `descriptor-form` is a call to a `flow/` function (or any expression
  that gives a descriptor); `:in` is followed by input references until the end of the clause. A source has no `:in`.
  Node options belong only inside the descriptor form, so there is one place to look.

The `flow` macro is a global macro. It expands into a call that builds the graph map at run time, with each node's
`:form` and `:loc` captured from the clause. It does not start anything. Evaluating it twice gives two equal graphs
(as far as functions are the same).

### pipeline

```lisp no-run
(pipeline orders-etl
  orders-queue
  (ch/map parse-order :parallel 4)
  (ch/filter valid?)
  (ch/batch 100)
  (ch/each save-batch))
```

`(pipeline name source step...)` is a linear flow. The first form after the name is the source: an expression that is
a channel, sequence or async function (it becomes a `:source` node), and each step is *written exactly as in an eager
`->>` chain* with `ch/` functions and the channel argument left out. So the same chain also runs directly:

```lisp no-run
(->> orders-queue
     (ch/map parse-order :parallel 4)
     (ch/filter valid?)
     (ch/batch 100)
     (ch/each save-batch))
```

The macro reads `ch/x` as `flow/x`; the table (below) guarantees the argument lists are identical. The result is a
graph whose edges chain each node to the previous one. An empty `(pipeline name source)` is a source with no
consumer, which is invalid (unread output).

**Node ids** in a pipeline are generated, in chain order:

1. An explicit `:id some-name` option on the step wins.
2. Otherwise, if the step's function argument is a symbol `f`, the id is `f`; a qualified `ns/f` gives `f`, and a leading
   `.` is dropped from a method symbol.
3. Otherwise (a lambda, a call such as `(partial g 1)`, a stage with no function) the id is the operation name (`map`,
   `filter`, `batch`, `distinct`), or `source` for the first form when it is not a symbol.
4. The source form, when a symbol, gives its id the same way.
5. De-duplication: explicit ids are reserved first. Then generated ids are taken in chain order; the first use of a
   name keeps it, later ones get `-2`, `-3`, and so on, skipping any that are reserved or taken. So a chain with two
   `(ch/map ... )` lambdas gives `map` and `map-2`.

`pipeline` works for the *kinds* with one input and one output (sources, stages, a final sink, with `ch/sink` for a
channel end). To branch, use `flow`. A pipeline cannot declare open ends, so it cannot be a subflow; write a `flow` for that.

## Policy

`:defaults` of a graph holds only what was written for it; the built-in values below, `flow/default-options`, apply beneath, so an inner graph's own `:defaults` win over the outer graph's for its nodes. Keys: `:buffer` (integer, default 16), `:overflow` (`:block`, default), `:on-error` (`:fail-flow`
default, `:skip`, or `:dead-letter`), `:dead-letter` (a channel, or the id of a sink node in the same graph),
`:parallel` (default 1), `:ordered` (default true).

`:on-error` actions:

- `:fail-flow`: the flow fails (see lifecycle). 
- `:skip`: the item is counted as an error, recorded in `:last-error`, and dropped.
- `:dead-letter`: the item is put to the dead-letter destination as `{:node id :value item :error exception}` and the
  flow continues. If the destination is a channel that blocks, the node blocks.

Per node, `(on-error id :retry n :backoff b :then action)` (or the options `:retry`, `:backoff`, `:on-error` directly
in the descriptor, which are the same data):

- `:retry n`: a failing call is retried up to `n` more times (n+1 attempts in all) before the action applies.
- `:backoff b`: milliseconds to wait between attempts, an integer or `{:initial 100 :factor 2 :max 5000}`; default 0.
- `:then action`: what to do once retries are exhausted; defaults to the resolved `:on-error`.

`:policies` holds rules for several nodes: a vector of maps `{:match selector :retry .. :backoff .. :then ..}` where
selector is `:all`, a kind (`:stage`), a stage op (`:map`) or a set of ids. They exist so that a generated
or transformed graph can set a rule for whole classes of node without touching each node. Resolution for a node, the
first that has the key: its own `:opts`, the first matching entry of `:policies` in order, `:defaults`.

In the `flow` form, `(on-error id ...)` clauses write into the node's `:opts` (`:retry`, `:backoff`, `:on-error`), and
policies are only built by code (`flow/add-policy`). Errors during `:drop-if` count as errors of the node.

## Validation

`(flow/validate graph)` returns a vector of problem maps, empty when valid. `(flow/check graph)` throws `FlowInvalid`
whose message lists every problem, one per line, if there are any. `flow/start` calls `check`. `flow` and `pipeline`
do not validate (so an unfinished graph can be built, rendered and edited); they only fail at once on a duplicate id or a malformed
clause, because those make the map ill-defined.

A problem: `{:code kw :node id-or-nil :message "..." :loc "file:line" :data {...}}`. The message is for people; the
other keys are for tools. Tests assert on `:code` and on key words of the message, which are the quoted parts below.
The messages begin `flow <name>: ` and, when there is a node, `node <id>: `. A problem also has `:detail`, the message without
that start, and `:level` (`:error` or `:warning`). A problem found in the inner graph of a subflow `outer` has the node `outer/inner`.
Graph-level problems (the `:defaults`, `:inputs` and `:outputs`) have node nil and come first.

| `:code`                | When                                              | Message must say                          |
|------------------------|---------------------------------------------------|-------------------------------------------|
| `:duplicate-id`        | an id is used twice (immediate, at construction)  | `node id "batch" is defined twice`, with both locations |
| `:reserved-id`         | an id is `defaults`, `on-error`, `flow`, or has `/` | the id and why it is reserved             |
| `:unknown-kind`        | `:kind` or stage `:op` not known                  | the kind and the known ones               |
| `:unbound-input`       | an edge's `:from` is not a node                   | `input "batchh" is not a node`, plus `did you mean "batch"?` when an id is within edit distance 2 |
| `:port-not-offered`    | an edge names a port the producer does not offer, or names none when the producer has ports, or names one when it has none | the port, the node, and the ports it does offer, e.g. `split route offers :urgent :normal :spam` |
| `:input-arity`         | wrong number of `:in` for the kind                | `a stage takes exactly 1 input, got 2`    |
| `:cycle`               | the graph has a directed cycle                    | the cycle as ids, `a -> b -> c -> a`; feedback loops are not allowed |
| `:unread-output`       | a node that has output has no consumer on one of its outputs (a split port, an unread stage) | `output :spam is not read` or `output is not read`, and a hint `connect it or end it with a sink` |
| `:mult-no-taps`        | a mult has no consumer                            | `mult has no taps; its items would be lost` |
| `:bad-option`          | an option not valid for the node, a wrong type, or a value out of range | the option, the node, the valid ones |
| `:missing-fn`          | a stage, split, pub, source or sink without its `:fn` | what is missing                           |
| `:dead-letter-no-destination` | `:dead-letter` used and `:defaults` has no `:dead-letter` | where to set it                  |
| `:bad-subflow`         | an unknown `:inputs` / `:outputs` target, a source as an input, an `:into` that is not an input port, is missing when there are several, or is used twice | the port and node |
| `:bad-reference`       | a malformed input reference (immediate, from `flow/ref`) | the reference and what is wrong           |
| `:bad-id`              | a node id that is not a symbol (immediate)        | the id                                    |
| `:bad-order`           | `:order` and `:nodes` do not hold the same ids (only a hand-built graph can) | the id                  |
| `:merge-one-input`     | a merge with one input (a warning)                | `a merge of one input is valid but pointless` |
| `:topic-not-read`      | a pub topic declared in `:ports` that no edge reads (a warning) | the topic                       |

A node with an unknown kind is reported only for that. A reference to an output counts as a reader of it, whatever its port, when
the output is a single one, so one mistake is not reported twice. Reading a node that has no output (a sink, or an `each` stage) is
`:port-not-offered`. `:duplicate-id` also covers an id listed twice in `:order`. The code order in the table is the order used,
except that the warnings come with the error of their group (`:merge-one-input` with `:input-arity`, `:topic-not-read` with
`:unread-output`).

Order of reporting: by node order, then by code order in the table. All problems are collected in one pass (do not stop at the first).
A merge with one input, and a `:pub` topic that is declared in `:ports` but never read, are *warnings*: problem
maps with `:level :warning`. `check` only throws for problems with level `:error` (the default). `start` ignores warnings.

Cycle detection works on the graph after subflows are flattened, using node ids as they are shown.

### Building and checking a graph

The functions below build the map by hand; the `flow` and `pipeline` forms do the same for you. Each node is made with
`flow/node` from a descriptor and the references it reads, and added with `flow/append-node`. Nothing is checked until you
ask: `double` has no consumer, so `validate` has a problem to report and `check` throws. Ending it with a sink makes the graph
valid, and `check` gives it back. A slip in an id is named in the message, with the nearest id.

```lisp
(define (add graph id descriptor & refs)
  (flow/append-node graph id (flow/node descriptor refs {:id id})))

(define g
  (-> (flow/graph 'demo)
      (add 'numbers (flow/source (list 1 2 3)))
      (add 'double (flow/map (lambda (x) (* x 2)) :parallel 2) 'numbers)))

(get g :order)
;=> #(numbers double)
(get (get (get g :nodes) 'double) :opts)
;=> {:parallel 2}
(get (first (get (get (get g :nodes) 'double) :in)) :from)
;=> numbers

(map (lambda (p) (get p :code)) (flow/validate g))
;=> (:unread-output)
(get (first (flow/validate g)) :message)
;=> "flow demo: node double: output is not read; connect it or end it with a sink"
(define done (add g 'save (flow/sink (lambda (x) x)) 'double))
(flow/validate done)
;=> #()
(get (flow/check done) :order)
;=> #(numbers double save)

(define typo (add g 'save (flow/sink (lambda (x) x)) 'doubel))
(get (second (flow/validate typo)) :message)
;=> "flow demo: node save: input \"doubel\" is not a node; did you mean \"double\"?"

(flow/check g)
;error> flow demo: node double: output is not read; connect it or end it with a sink
```

An input reference with options is normalised to its edge map:

```lisp
(define edge (flow/ref '(#(route :urgent) :buffer 10 :slide)))
(list (get edge :from) (get edge :port) (get edge :buffer) (get edge :overflow))
;=> (route :urgent 10 :slide)
```

## Lifecycle

```lisp no-run
(define fl (flow/start graph))      ; or (flow/start graph :name "nightly")
(flow/inspect fl)                   ; a snapshot, see below
(flow/pause fl)
(flow/resume fl)
(await (flow/drain fl))             ; close sources and finish what is in flight
(await (flow/wait fl))              ; wait for the end of the flow, however it ends
(await (flow/stop fl))              ; end now
```

`flow/start` validates (see `check`), creates one channel per edge (buffer and overflow resolved edge, then producer, then defaults),
starts the workers of each node as tasks of the scheduler and returns the running flow, a value for which the
functions below work. `flow/status` gives its status:

| Status       | Meaning                                                          |
|--------------|------------------------------------------------------------------|
| `:running`   | started, items may be moving                                     |
| `:paused`    | `pause` has taken effect (no worker starts a new item)           |
| `:draining`  | `drain` was called, and not all nodes are done                   |
| `:completed` | every node is `:done`, without a failure                         |
| `:stopped`   | `stop` was called and every worker has ended                     |
| `:failed`    | a node failed with `:fail-flow`, and every worker has ended      |

(`:created` is the status of a snapshot of a graph that was not started; see `inspect`.)

Each of `drain`, `wait`, `stop` gives a task that completes when the flow has reached a terminal status
(`:completed`, `:stopped` or `:failed`) with that status as its value. They do not throw. `wait` of a failed flow completes with
`:failed` and `(flow/error fl)` gives the exception that failed it, with `:node`, `:item` and `:attempts` in its data. This is
deliberate: a task that throws for an expected end hides the status. `(flow/result fl)` is shorthand: it awaits and
throws the error if the status is `:failed`.

**pause and resume.** `pause` gives a task for the status `:paused`. Each worker finishes the item it is working on,
puts the result (which may block) and then does not take another until `resume`. Sources stop pulling. Buffers keep their
items. `pause` on a pause, and `resume` on a running flow, do nothing. `stop` and `drain` work on a paused flow
(drain resumes it).

**drain.** Closes the flow's *sources* (a channel source is not closed, the flow stops taking from it; sequence and function
sources stop) and lets the close travel forward. Each node, once all its inputs are closed and empty, flushes (a `:batch`
emits the partial vector), closes its outputs and becomes `:done`. The task completes when the last node is done. `drain` on a failed or finished flow
returns that status at once.

**stop.** Stops now: workers are cancelled at their next wait, items in channels and in flight are discarded, every
channel is closed, no more `:each` or sink calls are made. A call that is running is allowed to return (no thread is aborted), but
its result is discarded. Source channels given by the caller are left open.

**Error propagation.** An error in a node's function is handled by the node's policy first (retries, then `:then`).
Only `:fail-flow` after retries ends the flow:

1. The node becomes `:failed` and records the error.
2. Every other node is cancelled as for `stop`, and all channels are
   closed *with the error*: a consumer that takes from an edge after it drains gets the error thrown (the channel
   protocol, `(close! ch err)`), so a hand-written stage sitting in the flow sees what happened.
3. The status becomes `:failed` when all workers have ended. The first failure wins; later errors are kept in
   `(flow/errors fl)`.

Until the last worker has ended, `inspect` reports the status `:running` with the failing node's `:state` already
`:failed`.

**Close propagation forward.** A node that ends (all inputs closed and drained, or an own `:done`) closes all its
output channels, normally. Close with error is only for failure. Closing is therefore "data first": items already in
a channel are delivered before the close is seen.

**Close propagation backward.** If a node's put to an output edge returns false (the edge was closed by its consumer, or
the consumer ended early), the producer treats the edge as ended:

- A node with one output ends: it closes its input edges, and the close continues upstream until a source, which stops
  reading (a channel source given by the caller is left open and unread).
- A `:split` or `:pub` ends when all of its ports have ended; items for an ended port are dropped and counted.
- A `:mult` removes the ended tap and ends when all its taps have ended.
- A `:merge` that has lost its output ends and closes all its inputs.

This is how a sink that fails or stops early shuts down the work that nobody will read.

**Ordering of `:ordered`.** With `:ordered true` (the default) a stage with `:parallel n` emits results in the order of its
input, for `:map`, `:filter` (the dropped items leave no gap) and `:mapcat` (all results of item *i*, in order, before any
of item *i+1*). Up to `n` items are in flight at once; a slow item holds back the results behind it, but not their
computation, until the reorder buffer (of size `n`) is full. A retry keeps the item's place. With `:ordered false`, results are emitted when
they finish, and only the order of the items *within one `mapcat` result* is kept. `:each` and sinks called with `:parallel` run in parallel and have
no output order. Across different edges and into a `:merge` there is never a guarantee, except that each input's own order is kept.
`:batch` and `:distinct` are sequential and keep the order.

### As built

How `flow/start` and the lifecycle functions behave where this page leaves a choice. The examples are in [Running a flow](flows-running.md).

- `flow/start` checks the graph and inlines its subflows (`flow/inline`), so the nodes that run, and the ids `inspect` reports, are the flattened ones. A graph with open `:inputs` or `:outputs` is refused. The running flow is a map with `:kind :running-flow`, `:graph`, `:flat`, `:name`, `:id` and the state its functions use.
- Stages, `merge`, `split` and `:each` run on the same `:run` functions as the eager `ch/` stages, which are given `:on-error :skip` and no `:retry`: the flow wraps each node's function itself, so the retries, the backoff, the counters and the policy (`:fail-flow`, `:skip`, `:dead-letter`) are the flow's, and an error in `:drop-if` is handled as an error of the node. A failure of a `mult`'s or `pub`'s key function, of a `batch` or `distinct`, or of a source fails the flow at once, whatever the policy.
- A `split` has one buffer for all of its ports, which is the first of its edges that sets one, else the node's. The taps of a `mult` and the topics of a `pub` are sized per edge.
- `:dead-letter` names a channel, which is put to (and is not closed), or the id of a sink of the flow, which then reads that sink's own input merged with the dead letters and ends after the other sinks have.
- `pause` holds each worker before it calls the node's function, and a source before it pulls, so an item that was already taken waits for `resume` in the worker. `stop` cancels waits (including a wait for an async function's task) and discards what is in the channels; a function that is running is allowed to return.
- A sink that is a channel takes only `:close-sink`; its `:parallel`, `:retry` and `:on-error` apply to function sinks.
- Channels given to the flow are never closed by `stop` or by failure, only by `:close-source` and `:close-sink` when the flow ends them.
- The status of a flow that has ended without failing is `:completed`, as in the table above. `flow/result` gives a map from the id of each sink or `:each` whose task gave a value to that value (empty for the usual sinks, whose work is their effect).
- `(flow/%node-stats fl)` and `(flow/%edge-stats fl)` are what `inspect` is built from: the first is a map from node id to `{:kind :op :state :workers :in :out :dropped :errors :last-error}` (`:workers` is `#(busy total)`), the second a vector in edge order of `{:from :port :to :into :buffer :overflow :depth :cap :pending-puts :pending-takes :closed :error :in :out :dropped}`. A node's `:in` and `:out` are the totals through the channels on its edges, and a source's `:in` is the items it pulled.
- Not done: a `mult` whose taps have all ended keeps taking and dropping items rather than closing its input, so backward close ends at the mult.

## Inspection

`(flow/inspect fl)` returns a snapshot, a plain map; `(flow/inspect graph)` gives the same shape for a graph that is not
running, with status `:created`, state `:idle` and zero counts, so renderers accept both. Nodes are keyed by the id of the flattened graph, so a node of a subflow is `outer/inner`. A snapshot is a consistent
read of counters (each counter is read once, but not all at one instant; this is stated so that tools do not assume a
total balance).

```text
{:name   triage
 :status :running                     ; also :created for a graph, and the statuses of start
 :id     7                            ; the id of the running flow, nil for a graph
 :at     1766371200000                ; milliseconds since the Unix epoch
 :graph  {...}                        ; the graph that was started
 :order  #(route enrich all store)    ; the ids of the nodes that run (subflows inlined), in the order of the renderers
 :nodes
 {enrich {:state   :blocked-on-put    ; #{:idle :running :blocked-on-put :blocked-on-take :done :failed}
          :workers #(4 4)             ; #(busy total)
          :in      1520               ; items taken since start
          :out     1500               ; items put since start
          :dropped 0                  ; items dropped by :drop-if, closed ports, :skip
          :rate    {:in 43.2 :out 41.0} ; items per second, as doubles, over the last 5 seconds
          :errors  2                  ; count, including those handled by retry
          :last-error {:at 1766371199000 :message "..." :item 17 :attempt 3}}} ; nil when none
 :edges
 #({:from route :port :normal :to enrich
   :depth 64 :cap 64                  ; :cap is nil for an unbounded buffer
   :pending-puts 3 :pending-takes 0
   :closed false})                    ; true after close, with :error when closed with one
 :diagnosis {:bottleneck store :reason :slow-consumer}}
```

**Rates.** The running flow keeps a short list of samples, each the time and the totals of every node, and each `inspect`
adds one (so the flow costs nothing for the rates until it is inspected, and a poll every 250 ms gives the window about 20
samples). A rate is the change in a total since the base sample, divided by the time between them: the base is the latest
sample at or before the start of the 5 second window, or the oldest sample there is. With one sample, or when no time has
passed, a rate is `0.0`. At most 64 samples are kept. The clock is `flow/%clock` and the timer that `subscribe` waits
on is `flow/%timer`, both atoms that hold a function, which tests replace: `(reset! flow/%clock (lambda () 1000))`, and
`(reset! flow/%timer (lambda (ms) ch))` where `ch` is a channel that is put to for each tick. A snapshot of a graph that was not started has `:id nil`, no
edges and every node `:idle` with zero counts and rates.

State definitions, for a node with workers: `:running` if at least one worker is executing the node's function;
`:blocked-on-put` if no worker is executing and at least one is waiting to put; `:blocked-on-take` if none is executing or
putting and at least one is waiting to take; `:idle` if the node has not started or is paused; `:done` after its
outputs are closed; `:failed` after a failing error. If there is a mix, the first in the order running, blocked-on-put,
blocked-on-take applies.

`:edges` lists in the order of the renderers (consumer order, then `:in` position). The triple `(:from :port :to)` is unique per edge: reading the same
output twice is a `:bad-option` problem (use a mult for two copies).

**`why-stuck`.** `(flow/why-stuck x)` takes a running flow or a snapshot, and is a pure function of a snapshot. It returns

```text
{:stuck?     true
 :bottleneck store                    ; node id, or nil when there is none
 :reason     :slow-consumer           ; see below
 :chain      #(route enrich all store) ; from the first blocked-on-put producer to the bottleneck
 :explanation "route is blocked putting to enrich (64/64) ... store is the slowest: 1 of 1 workers busy"}
```

and the snapshot's `:diagnosis` is `(select-keys (why-stuck snapshot) #(:bottleneck :reason))`, `nil` when not stuck.
The algorithm, in order; the first rule that matches decides:

1. status `:failed`, or a node that is `:failed` while the status is still `:running` (the flow is on its way down): reason
   `:failed`, bottleneck the failed node whose `:last-error :at` is the earliest.
2. status `:paused`: reason `:paused`, bottleneck nil.
3. Some node is `:blocked-on-put`. Follow its blocked edge (pending puts > 0) to the consumer; while the consumer is
   itself `:blocked-on-put` follow on (several: take the one whose chain is longest, ties by node order).
   The node where the chain ends is the bottleneck, reason `:slow-consumer` if it is `:running` with all workers busy,
   `:unbalanced-input` if it is a `:blocked-on-take` merge waiting on another input, `:blocked-sink` if it is a
   `:sink` or `:each` node that is `:running` (this is asked first, so a busy sink is `:blocked-sink` and never
   `:slow-consumer`). The chain starts at the blocked-on-put node whose chain is longest, ties by node order.
4. No node is blocked on put, no node is `:running`, and some source is `:blocked-on-take`: reason `:starved`, bottleneck the first such source in
   node order, chain just that node: the outside world is not giving items.
5. Otherwise `:stuck?` is false, and the other keys nil.

A status other than `:running`, `:draining` or `:paused` (and not `:failed`) is not stuck. A snapshot without `:order` is read in the order of its node ids as text.

`:stuck?` is a statement about one snapshot, not about time: a flow under load is often `blocked-on-put` for an
instant. UIs show `:diagnosis` only when it holds in two snapshots in a row.

## Watching

`(flow/subscribe fl f [:every ms])` calls `f` with a snapshot at once and then every `ms` milliseconds (default 500), and
once more with the snapshot of the end when the flow has ended, which ends the calls. A flow that has ended gives one call.
It returns a function of no arguments that unsubscribes (idempotent). `f` is called from a process of the subscription,
one call at a time, whichever thread subscribed or unsubscribes. A flow with no subscriber does no work for it. A subscriber that
throws ends its own subscription.

`(watch fl [:every ms])` is a subscription whose function is `(display! (update-display id snapshot))`, with the id
`"flow-<flow id>"`, so a host that draws replaces the earlier picture with the next. It returns `{:kind :flow-watch :id id :stop f}`
and `(stop-watch handle)` stops it. It runs as a process of its own, so the flow does not wait for it, and the last frame is the
snapshot of the end.

`(display! value)` is the call that makes a display while a program runs, as a returned value does at its end: a host sets `Evaluator.DisplaySink`
(the REPL, the playground and so the docs pane do), and without one the plain text is printed. A running flow is *displayed* as
the bundle of its current snapshot, so evaluating one shows its state once.

## Renderers

`(flow/->ascii x)`, `(flow/->mermaid x)`, `(flow/->dot x)` take a graph or a snapshot and return a string. They are
pure functions of the data (no clock, no randomness, no environment), and they end the text with no trailing newline.
Given a graph, they draw structure only. Given a snapshot (a map with `:status` and a `:graph`, as `inspect` returns), they add state; a
node that the snapshot does not mention is `:idle` and an edge it does not mention has no occupancy. Reading is by the `:order` of the
graph, never the order of the `:nodes` map, so equal graphs give equal text. A graph with no nodes draws as its frame only (an empty string
in ASCII). A graph or a snapshot is also *displayed* (see [showing more than text](displayables.md)) as a bundle of `text/plain`, the ASCII text, and
`text/vnd.mermaid`, so that evaluating one draws it.

**Subflows.** A subflow node with nodes is not itself a node of the picture: it is a cluster around its inner nodes, which are drawn with
their full ids `outer/inner`. An edge that reads a subflow lands on the inner node its `:into` port names (the only input port when it
is not written, and the first inner node when no port is named), and an edge that reads one of its outputs starts at the inner node that the output port names (the last inner node
likewise). A subflow with no nodes is drawn as an ordinary node. The ids of a snapshot's
nodes for the inner nodes are the full ids too, and so are the `:from` and `:to` of its edges, which are those of the edges as drawn (an edge into a subflow is keyed by the inner node it lands on).

**Ordering.** Nodes in `:order`. Edges grouped by consumer in node order, within a consumer in `:in` order.

**Node text.** The label is the node's `:label`, which is the id as a string unless it was given one. The detail is, by kind: `source`; for a stage the op, then ` x<n>` when
`:parallel` is more than 1, and for batch ` <n>`; `split :urgent :normal`; `merge`; `mult`; `pub`; `sink`;
`subflow`. Examples: `map x4`, `batch 100`, `filter`. ASCII shows the full id (`outer/inner`) for a node whose label is its own id.

**Edge text.** The edge label is the port name without the colon, and if a buffer is set on the edge, `<overflow> <n>`
(`slide 10`, `drop 5`, `block 3`; a plain `:buffer n` shows `buf n`), joined by `, `. A snapshot
adds the occupancy `depth/cap` (`3/64`, `3/*` when unbounded) as the label when the edge has no other label, and after
a `; ` when it has.

### Mermaid

- First line `flowchart LR`; indent two spaces, and two more for each cluster around.
- Node ids are the Lispish ids sanitised, prefixed `n_`: each character that is not an ASCII letter or digit is
  replaced as follows: `-` and `.` by `_`, `?` by `_q`, `!` by `_x`, `*` by `_s`, `>` by `_to`, `<` by `_from`, `/` by `__`
  and anything else by `_`. If two ids give the same text, the later one in node order gets `_2`, `_3`, and so on. The
  mapping depends on the graph only, so a UI can compute it from the graph and patch a node by its sanitised id. The
  function is public: `(flow/mermaid-id id)` gives the text for one id, and when collisions matter `(flow/mermaid-ids graph)` gives the map from each id
  (the ids of the nodes in subflows as `outer/inner` symbols too, and the subflow's own id for its cluster) to its text.
- A node: `<id><open>"<b><label></b><br/><i><detail></i>"<close>` with the shapes: source `(["..."])`, stage `["..."]`, split and pub
  `{"..."}`, merge `(("..."))`, mult `{{"..."}}`, sink `[["..."]]`. Text is escaped with Mermaid's entity codes: `#` is `#35;`, `"` is `#quot;`, `<` and `>` are `#lt;` and `#gt;`, `&` is `#amp;`, a backtick is `#96;`, a line
  break is `<br/>`. The same escapes apply to edge labels, in which `|` is `#124;` as well.
- A subflow is `subgraph <mermaid-id>["label"]` ... `end` around its inner nodes (whose ids contain `__`); inner
  nodes are drawn with their full ids.
- In a snapshot, each node declaration ends with `:::<class>` where the class is `idle` (for `:idle`), `running`,
  `blocked` (for `:blocked-on-put` and `:blocked-on-take`), `failed`, `done`. Graphs have no class suffix.
- Edges: `from --> to`, or `from -->|label| to`. A label of only letters, digits, spaces and `, / * _ . -` is written as it is, and any other
  (a `;` or a bracket, as in a label with an occupancy) in quotes after the escapes: `from -->|"slide 10; 3/16"| to`.
- A snapshot has a key, unless `:key false` is given, as a column of its own before the flow, and the flow is a block of
  its own beside it. First `subgraph zkey["Key"]`, `direction TB`, a node
  `zkey_<class>["<b><class></b><br/><i>what it says</i>"]:::<class>` for each of the five classes, a line that chains them
  with links that are not drawn, `zkey_idle ~~~ zkey_running ~~~ ...`, and `end`. Then the nodes and edges as
  `subgraph zflow["Flow"]`, `direction LR`, those lines indented by two more spaces, and `end`, and then `zkey ~~~ zflow`,
  so that the flow follows the key, to its right. The ids start with `zkey` and `zflow`, which no node's id does, as those
  start with `n_`. A UI that patches the classes of the nodes asks for `:key false`, which has no wrapper either.
- Then, always, exactly these five lines, in this order, so a UI can patch classes:

```text
  classDef idle fill:#eee,stroke:#999,color:#333
  classDef running fill:#cfe8ff,stroke:#2b7bd6,color:#123
  classDef blocked fill:#ffe9b3,stroke:#d69a00,color:#432
  classDef failed fill:#ffc9c9,stroke:#d62b2b,color:#400
  classDef done fill:#d4f2d4,stroke:#2b9a2b,color:#042
```

### DOT

`digraph "<name>" {` then `  rankdir=LR;`, then `  node [shape=box];`. Nodes: `  "<id>" [label="<id>\n<detail>" shape=<shape>];` with shapes
source `ellipse`, stage `box`, split and pub `diamond`, merge `circle`, mult `hexagon`, sink `box3d`. In a snapshot
add `style=filled fillcolor="<color>"`, with the fill colours of the classes above. Edges: `  "a" -> "b";` or
`  "a" -> "b" [label="<label>"];`. A subflow is `subgraph "cluster_<id>" { label="<id>"; ... }`. The text ends with `}`.
Strings escape `"` and `\`.

### ASCII

- If the graph is one chain (every node has at most one input and at most one output edge, the graph is connected, and
  there is a single source), it is one line: `id (detail) --> id (detail) --> ...`.
- Otherwise, one block per node in topological order (ties by node order): the line `id (detail)`, then for each
  out edge, ordered by consumer order, a line indented two spaces: `--> consumer` or `[:port] --> consumer`, followed
  by ` [label]` when the edge has a buffer label. A node with no out edge has no lines under it.
- A snapshot appends to the node line ` [state workers in=<in> out=<out>]`, for example ` [blocked-on-put 4/4 in=1520 out=1500]` (`workers` is `busy/total`,
  and left out when the snapshot has none), and to each edge line ` (<depth>/<cap>)` after the buffer label. A node the snapshot does not mention has no suffix.
- In the one-line form an edge with a port or buffer label, or an occupancy, is drawn `--[label](depth/cap)-->` instead of `-->`, each part only when there is one.
- A cycle (which `validate` reports) is drawn all the same: the nodes that cannot be placed come after the others, in node order.

### Golden outputs

A linear pipeline:

```lisp no-run
(pipeline orders-etl
  orders-queue
  (ch/map parse-order :parallel 4)
  (ch/filter valid?)
  (ch/batch 100)
  (ch/each save-batch))
```

The node ids are `orders-queue`, `parse-order`, `valid?`, `batch`, `save-batch`.

`(flow/->ascii g)`:

```text
orders-queue (source) --> parse-order (map x4) --> valid? (filter) --> batch (batch 100) --> save-batch (each)
```

`(flow/->mermaid g)`:

```text
flowchart LR
  n_orders_queue(["<b>orders-queue</b><br/><i>source</i>"])
  n_parse_order["<b>parse-order</b><br/><i>map x4</i>"]
  n_valid_q["<b>valid?</b><br/><i>filter</i>"]
  n_batch["<b>batch</b><br/><i>batch 100</i>"]
  n_save_batch["<b>save-batch</b><br/><i>each</i>"]
  n_orders_queue --> n_parse_order
  n_parse_order --> n_valid_q
  n_valid_q --> n_batch
  n_batch --> n_save_batch
  classDef idle fill:#eee,stroke:#999,color:#333
  classDef running fill:#cfe8ff,stroke:#2b7bd6,color:#123
  classDef blocked fill:#ffe9b3,stroke:#d69a00,color:#432
  classDef failed fill:#ffc9c9,stroke:#d62b2b,color:#400
  classDef done fill:#d4f2d4,stroke:#2b9a2b,color:#042
```

`(flow/->dot g)`:

```text
digraph "orders-etl" {
  rankdir=LR;
  node [shape=box];
  "orders-queue" [label="orders-queue\nsource" shape=ellipse];
  "parse-order" [label="parse-order\nmap x4" shape=box];
  "valid?" [label="valid?\nfilter" shape=box];
  "batch" [label="batch\nbatch 100" shape=box];
  "save-batch" [label="save-batch\neach" shape=box];
  "orders-queue" -> "parse-order";
  "parse-order" -> "valid?";
  "valid?" -> "batch";
  "batch" -> "save-batch";
}
```

The same flow as a snapshot where `parse-order` is running and `valid?` is blocked, `(flow/->mermaid (flow/inspect fl))`
differs from the graph's text only in the node lines, which end `:::idle` for `orders-queue` and `batch` and
`save-batch`, `:::running` for `parse-order` and `:::blocked` for `valid?`, and in two edge labels:
`n_parse_order -->|3/16| n_valid_q`.

The branching flow is the `triage` flow shown under *flow* above (without its `on-error` clause).

`(flow/->ascii g)`:

```text
tickets (source)
  --> route
route (split :urgent :normal :spam)
  [:normal] --> enrich
  [:urgent] --> all
  [:spam] --> drop-spam
enrich (map x4)
  --> all [slide 10]
all (merge)
  --> store
store (sink)
drop-spam (each)
```

`(flow/->mermaid g)`:

```text
flowchart LR
  n_tickets(["<b>tickets</b><br/><i>source</i>"])
  n_route{"<b>route</b><br/><i>split :urgent :normal :spam</i>"}
  n_enrich["<b>enrich</b><br/><i>map x4</i>"]
  n_all(("<b>all</b><br/><i>merge</i>"))
  n_store[["<b>store</b><br/><i>sink</i>"]]
  n_drop_spam["<b>drop-spam</b><br/><i>each</i>"]
  n_tickets --> n_route
  n_route -->|normal| n_enrich
  n_route -->|urgent| n_all
  n_enrich -->|slide 10| n_all
  n_all --> n_store
  n_route -->|spam| n_drop_spam
  classDef idle fill:#eee,stroke:#999,color:#333
  classDef running fill:#cfe8ff,stroke:#2b7bd6,color:#123
  classDef blocked fill:#ffe9b3,stroke:#d69a00,color:#432
  classDef failed fill:#ffc9c9,stroke:#d62b2b,color:#400
  classDef done fill:#d4f2d4,stroke:#2b9a2b,color:#042
```

The ASCII text lists the nodes in topological order with ties broken by node order. For `triage` that is the
definition order: tickets, route, enrich, all, store, drop-spam.

## Transforms

All transforms are pure: they take a graph and return a new graph and never change the argument. Each one checks its
result with `flow/check` and throws `FlowInvalid` with the problems when the result would not be a valid graph, so
a transform never hands back a graph that `start` would refuse. An edit that has to pass through an invalid state is
made in one step: `reconnect` moves an edge, and `replace-node` swaps a node, where a `disconnect` and a `connect`
would leave a node unbound in between. A transform also refuses what makes the map ill-defined (an unknown id, a
duplicate id, a malformed reference), each with its own code: `:unknown-node`, `:duplicate-id`, `:has-consumers`,
`:cannot-splice`, `:duplicate-edge`, `:no-such-edge`, `:not-subflow`, `:bad-subflow`.

```lisp no-run
(flow/add-node graph id descriptor :in ref...)   ; appends to :order; :in optional; throws on duplicate id
(flow/replace-node graph id descriptor-or-fn)   ; same position, same :in, same consumers
(flow/remove-node graph id)                     ; or (flow/remove-node graph id :splice true)
(flow/connect graph from-ref to-id)             ; appends an edge to to-id's :in; from-ref as an input reference
(flow/disconnect graph from-ref to-id)          ; removes the edge
(flow/reconnect graph from-ref to-id new-ref)   ; reads new-ref in place of from-ref, in the same position
(flow/diff graph-a graph-b)                     ; data, see below
(flow/diff-summary diff)                        ; the diff as lines of text
(flow/inline graph id...)                       ; flattens the subflow nodes (all, at any depth, with no ids)
(flow/outline graph)                            ; a compact summary of a graph
(flow/add-policy graph match :retry n ...)      ; appends a rule to :policies
(flow/with-fixture graph {'id1 r1 'id2 r2})   ; replace-node for several nodes, for tests
```

- `add-node`: `descriptor` is what a `flow/` function returns. `:in` refs are normalised. `:label`, `:loc` and `:form`
  may follow the refs; without them the label is the id and `:loc` and `:form` are nil.
- `replace-node`: with a descriptor, the node's `:kind` may change only if the new kind accepts the old inputs and
  consumers (otherwise the transform throws); the node keeps `:in` and its `:label` and `:loc`, but not its `:form`,
  which described the old node, and every consumer's edge `#(id port)` stays. With anything that is not a descriptor, only
  `:fn` is replaced and the rest of the node, `:form` included, is kept: the test double, as in
  `(flow/replace-node g 'save-batch (lambda (batch) (swap! saved concat batch)))`. Replacing a source with
  a channel or sequence works the same.
- `remove-node`: a node that is still read is an error (`:has-consumers`, naming the consumers), *unless* `:splice true`,
  which is allowed for nodes with exactly one input and one unnamed output: each consumer edge is
  rewired to read the removed node's producer, keeping the consumer's edge options. A source, a sink, a split, a pub, a
  mult and a subflow cannot be spliced. The result must still check, so removing the last reader of a node is an error
  until the node is removed too (or read by another).
- `connect`: refuses a `to-id` that is not a node. It does not check that the port
  exists; the check of the result does. Connecting twice the same edge is an error. `disconnect` refuses an edge that is
  not there.
- `diff` returns `{:nodes {:added [ids] :removed [ids] :changed {id {:kind [a b] :form [a b] ...}}}
  :edges {:added [[from port to] ...] :removed [...]} :defaults [a b] :policies [a b]}`, with empty collections omitted
  (so `(empty? (diff g g))` is true). A node is `:changed` when its map differs after dropping `:fn`, `:loc` and `:in`
  from the comparison; the changed keys are named with `[old new]` pairs. `:in` is named only when an edge's options
  or the order of the edges changed with no edge added or removed. Ids are in the `:order` of the graph that has them;
  `(diff a b)` and `(diff b a)` swap added and removed and flip each pair.
- `outline` returns a vector, in node order, of `#(id kind inputs)`, where `kind` is the stage op for a stage and the
  node kind otherwise, and each input is the id read, or `#(id port)`.

**Subflow embedding by transform.** `(flow/add-node g 'enrich (flow/subflow enrichment) :in 'tickets)` embeds with the
rules of the subflow kind. `(flow/inline g 'enrich)` flattens one subflow node (what `start` does for all), renaming
its inner nodes `enrich/lookup`; `(flow/inline g)` flattens every subflow, at any depth, so a nested one is
`enrich/inner/lookup`. The edges that fed the subflow feed the inner node of the port they named, keeping their
options; the consumers of the subflow read the inner node of the output port. An inner `:defaults` entry becomes an
option of each inner node that takes it and has not got its own, and the inner `:policies` are appended to the outer
ones, aimed at the prefixed nodes they matched.

A running flow is never edited. To change a flow, transform the graph and start a new flow; live rewiring is out of
scope for this specification.

## The ch and flow modules

Both modules are generated from one table, so a name is in both with the same arguments and options.

- **`ch/`** is *eager*. A function runs the stage on the channels now and returns its output channel. The channel is
  the **last** argument, so `->>` chains work: `(ch/map f :parallel 4 in)`. Options are keyword pairs before the
  channel. The function takes ownership of `in`: the output channel is closed when `in` is closed and drained.
  The channel primitives (`chan`, `close!`, `chan-take`, `chan-put`) are plain functions of the language, not in `ch/`.
- **`flow/`** *describes*. The same name with the same arguments, without the channel, returns a descriptor.

The shapes for the stages that do not have one output:

| Name                     | `ch/` returns                                  | `flow/` returns |
|--------------------------|------------------------------------------------|-----------------|
| `ch/each f in`           | a task that completes when `in` has drained   | a stage descriptor |
| `ch/split classify :ports #(..) in` | a map from port to channel         | a split descriptor |
| `ch/merge in...`         | one channel; the exception to channel-last: `(ch/merge opts... in-a in-b)` | a merge descriptor, no inputs |
| `ch/mult in`             | a mult; `(ch/tap m)` gives a channel           | a mult descriptor |
| `ch/pub key-fn in`       | a pub; `(ch/sub p topic)` gives a channel      | a pub descriptor |
| `ch/sink x in`           | a task that completes when `in` has drained    | a sink descriptor |

`ch/source` is not in the table; a source is a channel (or `flow/source` of one).

### defstage

Each entry is declared once, in `lib/core/flow.lsp`, with `defstage`. The fields:

```lisp no-run
(defstage map
  :kind   :stage
  :op     :map
  :args   (f)                         ; positional arguments before the options, names for docs and arity
  :fn-arg f                           ; the argument that is the node's :fn; the others become options
  :opts   (:parallel :ordered :buffer :drop-if :retry :backoff :on-error :id :label)
  :output :one                        ; :one, :none, :ports (split), :taps (mult), :topics (pub)
  :doc    "A stage node with one item out, (f item), for each item in.")
```

`defstage` takes keyword and value pairs, where `:args` and `:opts` are written as lists and not evaluated. It records the entry and
defines `flow/map`. There is no `:run` in the form: the worker is attached to the entry with
`(flow/stage-run! :map f)`, and read back from `(get (flow/stage :map) :run)`. `(flow/stage op)` gives one entry.

- `:args` and `:opts` drive both modules: the `ch/` function is `(fn [& args-opts-in])` split as args, option pairs, then
  the last argument as the input channel (where `:output` allows an input at all); the `flow/` function takes args and
  option pairs. Both validate unknown and ill-typed options with the same `:bad-option` message.
- `:run` (once attached) is the only code the interpreter needs: `flow/start` calls the same `:run` for each node, passing the
  edges' channels. So the eager and the described flow cannot drift.
- `:doc` is the docstring of both functions; the ratchet for undocumented builtins applies.
- A table entry is a map held in `flow/stages`, a map from op keyword to entry, readable by tools (the renderers and `validate` use `:opts` and `:output`).

### Option vocabulary

One list of options, valid on stage operations except where a column says otherwise, in both modules.

| Option      | Value                      | Default              | Meaning                                                              |
|-------------|----------------------------|----------------------|----------------------------------------------------------------------|
| `:parallel` | integer 1 or more          | 1                    | workers for the stage (`map`, `filter`, `mapcat`, `each`)            |
| `:ordered`  | boolean                    | true                 | emit results in input order, see Ordering                            |
| `:buffer`   | integer 0 or more          | the graph `:defaults` | buffer of the stage's output edges; an edge's own buffer wins       |
| `:overflow` | `:block`, `:slide`, `:drop`| `:block`             | what a full output buffer does, with the same precedence             |
| `:drop-if`  | function                   | none                 | drop items before the operation, see stage                           |
| `:retry`    | integer 0 or more          | 0                    | retries of a failing call                                            |
| `:backoff`  | ms or `{:initial :factor :max}` | 0               | wait between retries                                                 |
| `:on-error` | `:fail-flow`, `:skip`, `:dead-letter` | the graph `:defaults` | action once retries are exhausted                       |
| `:id`       | symbol                     | generated            | node id (in `pipeline`)                                              |
| `:label`    | string                     | the id               | label for people                                                     |
| `:size` / `:timeout` | batch                | none                 | `(flow/batch n :timeout ms)`; `n` is positional                      |
| `:by`       | function                   | identity             | `distinct` key                                                       |
| `:ports`    | vector of keywords         | none                 | `split` (required), `pub` (optional)                                 |
| `:close-source`, `:close-sink` | boolean | false            | whether the flow closes a channel it was given                       |

Edge options (`:buffer`, `:overflow`) are the same words: on an edge they belong to one connection and have priority.

`:buffer` given on a `flow/` descriptor sets the node option; on the eager side it sets the output channel's buffer. The
default there is 0, a rendezvous, matching channels; the graph default is 16 because a flow is for throughput.
This is the one difference between the modules and it is stated here so that nobody is surprised: the `:buffer` default is
`(:buffer defaults)` in a flow (16) and 0 in `ch/`.

## The stage table

Each [channel stage](channel-stages.md) is also an entry of the stage table that describes flows. `(get (flow/stage :map) :run)` is the
function that runs the op on channels: it is called with the node's positional arguments, then its options as keyword
pairs, then the input channel (or, for `:merge`, the input channels). `(apply run f :parallel 4 (list in))` is the same
as `(ch/map f :parallel 4 in)`.

### Mult and pub runners

`flow/mult` and `flow/pub` describe the same nodes, and the stage table holds their runners for `flow/start`:
`((get (flow/stage :mult) :run) node source taps)` with the output channels as a vector, and
`((get (flow/stage :pub) :run) node source topics)` with a map from topic to a vector of channels. Each gives the mult
or pub.

## Where each piece lives

| Part | Functions |
|------|-----------|
| graph model | `flow/graph`, `ref`, `node`, `append-node`, the `flow/<op>` descriptors, `validate`, `check`, `stages`, `stage`, `stage-run!`, `options`, `default-options`, `defstage` |
| forms | `flow` and `pipeline` (`lib/core/flow-macros.lsp`), `form-loc`, id generation; the `ch/<op>` stages |
| running | `flow/start`, `run`, `status`, `pause`, `resume`, `drain`, `stop`, `wait`, `result`, `error`, `errors` |
| drawing | `->ascii`, `->mermaid`, `->dot`, `->svg`, `mermaid-id`, `mermaid-ids` ([drawing a flow](flow-render.md)) |
| transforms | `add-node`, `replace-node`, `remove-node`, `connect`, `disconnect`, `reconnect`, `diff`, `diff-summary`, `inline`, `outline`, `add-policy`, `with-fixture` |
| inspection | `inspect`, `why-stuck`, `subscribe`, `watch`, `stop-watch` |
| metrics | the meter `Lispish.Flows` ([flow metrics](flow-metrics.md)) |

Everything is plain Lispish data, so each part reads what another builds through the shapes on this page.
