# Flows and pipelines

A flow is a description of how values move through steps: where they come from, what is done to them, and where they
go. The `flow` and `pipeline` forms write one down as plain data. They check it, and tell you where a slip is, but they
do not start anything: a flow that is defined has run nothing and has opened nothing. The data model, the options and
the rules of checking are in the [specification](flow-spec.md); this page is about writing the two forms.

## The flow form

`(flow name clause...)` defines `name` as a graph and gives the graph. A clause is a node, written as
`(id descriptor-form :in ref...)`. The descriptor form is a call of a `flow/` function, such as `(flow/map f
:parallel 4)`, and the references after `:in` say which nodes it reads. A source reads nothing, so it has no `:in`.

```lisp
(define (parse-order line) (vector line (count line)))
(define (valid? fields) (> (second fields) 3))

(flow orders
  (lines   (flow/source (list "a,1" "b,2" "oops")))
  (parse   (flow/map parse-order :parallel 4) :in lines)
  (checked (flow/filter valid?) :in parse)
  (show    (flow/sink println) :in checked))

(get orders :order)
;=> #(lines parse checked show)
(get (get (get orders :nodes) 'parse) :opts)
;=> {:parallel 4}
(get (first (get (get (get orders :nodes) 'checked) :in)) :from)
;=> parse
```

The functions in the descriptors are evaluated when the form is, but only to get their values. The source above has not
read its list. Each node records the form it was written as, and the line it is on, for tools that show the graph:

```lisp
(define (parse-order line) (vector line (count line)))
(flow shown
  (lines (flow/source (list "a,1")))
  (parse (flow/map parse-order :parallel 4) :in lines)
  (show  (flow/sink println) :in parse))

(get (get (get shown :nodes) 'parse) :form)
;=> (flow/map parse-order :parallel 4)
(get (get (get shown :nodes) 'parse) :loc)
;=> "<input>:4"
```

The location is `file:line`, and `<input>` stands for text that is not in a file.

### Saying what each part is for

A flow, and each node in it, can have a docstring: a sentence that says what it is for. For the flow it follows the name,
and for a node it goes between the id and the descriptor, as a docstring follows a function's name. Nothing runs
differently, but it is kept with the graph, and the [diagrams](flow-render.md#docstrings) show it, so that a diagram can
be read without the code beside it:

```lisp
(flow tidy
  "Reads the orders and prints the valid ones."
  (lines "Where the orders come from." (flow/source (list "a,1" "oops")))
  (valid "Keeps an order that has a count." (flow/filter (lambda (line) (.Contains line ","))) :in lines)
  (show  (flow/sink println) :in valid))

(get tidy :doc)
;=> "Reads the orders and prints the valid ones."
(get (get (get tidy :nodes) 'valid) :doc)
;=> "Keeps an order that has a count."
```

A step of a `pipeline`, which has no clause of its own, takes `:doc "..."` among its options, as does a descriptor:
`(flow/sink println :doc "Prints each one.")`. Write the first sentence to say what the node does, as the diagrams show
only that, and the rest to say why.

## Inputs

An input reference is an id, `#(id :port)` for one output of a node that has several, or either of those in a list
with options for the edge: `(id :buffer 10 :slide)`, and `(id :into :port)` for the input port of a subflow.
`split`, `mult` and `merge` are written the same way as the other nodes:

```lisp
(define (urgent? x) (> x 100))
(define (classify x) (if (urgent? x) :urgent :normal))

(flow triage
  (defaults :buffer 64 :on-error :skip)
  (numbers (flow/source (list 1 200 3)))
  (route   (flow/split classify :ports #(:urgent :normal)) :in numbers)
  (slow    (flow/map inc :parallel 2) :in #(route :normal))
  (all     (flow/merge) :in #(route :urgent) (slow :buffer 10 :slide))
  (done    (flow/sink println) :in all)
  (on-error slow :retry 3 :backoff 200 :then :skip))

(= (get triage :defaults) {:buffer 64 :on-error :skip})
;=> true
(= (get (get (get triage :nodes) 'slow) :opts) {:parallel 2 :retry 3 :backoff 200 :on-error :skip})
;=> true
```

The other clauses of a flow are

- `(defaults :key value ...)`, at most one, whose values are evaluated; a `:dead-letter` that names a node of the flow is
  the id, and any other is evaluated, as a channel is;
- `(on-error id :retry n :backoff b :then action)`, which sets those options of the node, wherever it is in the form;
- `(:inputs {port id})` and `(:outputs {port id})`, which name the open ends of a graph that is used as a subflow;
- `(pipeline ...)`, see below.

A graph with open ends embeds in another with `flow/subflow`:

```lisp
(flow enrichment
  (:inputs  {:in lookup})
  (:outputs {:out clean})
  (lookup (flow/map inc))
  (clean  (flow/map dec) :in lookup))

(flow with-enrichment
  (feed   (flow/source (list 1 2 3)))
  (enrich (flow/subflow enrichment) :in feed)
  (out    (flow/sink println) :in enrich))

(get (get (get with-enrichment :nodes) 'enrich) :kind)
;=> :subflow
```

## The pipeline form

A flow that is one line, each node reading the one before, is easier to write as a chain.
`(pipeline name source step...)` takes the source, then each step written as it would be in an eager `->>` chain, with
the `ch/` names and the channel left out. The `flow/` names are accepted too, and mean the same:

```lisp
(define (fetch-links page) (list page page))
(define (keep? link) true)
(define pages (list "a" "b"))

(pipeline crawl
  pages
  (ch/mapcat fetch-links :parallel 8)
  (ch/filter keep?)
  (ch/batch 100)
  (ch/each println))

(get crawl :order)
;=> #(pages fetch-links keep? batch println)
(get (get (get crawl :nodes) 'fetch-links) :form)
;=> (flow/mapcat fetch-links :parallel 8)
```

The ids are made from the names of the functions: the last part of a qualified name, without the dot of a method. A
step with no function, or with a lambda, is named for what it does, and the first form is `source` when it is not a
symbol. A name that is already used gets `-2`, `-3`, and so on, and an `:id` written in a step wins and is reserved
before any other is made up:

```lisp
(pipeline numbers-out
  (list 1 2 3)
  (ch/map (lambda (x) (* x 2)))
  (ch/map (lambda (x) (+ x 1)) :id bump)
  (ch/map (lambda (x) (- x 1)))
  (ch/sink println))

(get numbers-out :order)
;=> #(source map bump map-2 println)
```

A pipeline has one input and one output at each step, so it has sources, stages and a final sink only. To branch, use
`flow`. In a flow, a `(pipeline source step...)` clause adds such a line, and `(pipeline :in ref step...)` continues
from a node:

```lisp
(define (kind-of x) (if (> x 1) :big :small))

(flow mixed
  (numbers (flow/source (list 1 2 3)))
  (route   (flow/split kind-of :ports #(:big :small)) :in numbers)
  (pipeline :in #(route :big) (ch/map inc) (ch/each println))
  (little  (flow/sink println) :in #(route :small)))

(get mixed :order)
;=> #(numbers route inc println little)
```

## Transforming a flow

A flow is a value, so it is changed by making another. The functions in `flow/` that do it take a graph and give a new
one, leave the first as it was, and check what they return, so a transform that would make a broken flow says why
instead. The names are in the [specification](flow-spec.md); here are the everyday ones.

```lisp
(define (shout s) (.ToUpper s))

(flow greet
  (names (flow/source (list "ann" "bob")))
  (loud  (flow/map shout) :in names)
  (show  (flow/sink println) :in loud))

(define audited
  (flow/add-node greet 'audit (flow/sink println) :in 'loud))

(flow/outline audited)
;=> #(#(names :source #()) #(loud :map #(names)) #(show :sink #(loud)) #(audit :sink #(loud)))
(get greet :order)
;=> #(names loud show)
```

`flow/diff` says what differs between two graphs, as data that a test can read, and `flow/diff-summary` as text:

```lisp
(flow pair
  (xs (flow/source (list 1 2)))
  (ys (flow/map inc) :in xs)
  (zs (flow/sink println) :in ys))

(define wider (flow/add-node pair 'more (flow/sink println) :in 'ys))

(get (get (flow/diff pair wider) :nodes) :added)
;=> #(more)
(flow/diff-summary (flow/diff pair wider))
;=> "added node more\nadded edge ys -> more"
(empty? (flow/diff pair pair))
;=> true
```

`flow/remove-node` refuses a node that something still reads, unless `:splice true` joins its neighbours; `flow/connect`,
`flow/disconnect` and `flow/reconnect` change one edge; `flow/replace-node` swaps a node in place:

```lisp
(flow chain
  (xs (flow/source (list 1 2)))
  (a  (flow/map inc) :in xs)
  (b  (flow/map inc) :in a)
  (zs (flow/sink println) :in b))

(flow/outline (flow/remove-node chain 'a :splice true))
;=> #(#(xs :source #()) #(b :map #(xs)) #(zs :sink #(b)))
(flow/remove-node chain 'a)
;error> flow chain: node a: cannot be removed yet: b still reads from it
```

`flow/inline` flattens a subflow into its graph, naming the inner nodes `outer/inner`:

```lisp
(define enrichment
  (flow enrichment
    (:inputs  {:in lookup})
    (:outputs {:out tidy})
    (lookup (flow/map inc))
    (tidy   (flow/map dec) :in lookup)))

(flow orders
  (src (flow/source (list 1 2)))
  (enrich (flow/subflow enrichment) :in src)
  (out (flow/sink println) :in enrich))

(flow/outline (flow/inline orders))
;=> #(#(src :source #()) #(enrich/lookup :map #(src)) #(enrich/tidy :map #(enrich/lookup)) #(out :sink #(enrich/tidy)))
```

### Testing a flow with its ends swapped

A flow is tested by giving it a source of known values and a sink that collects, in place of the real ones.
`flow/with-fixture` takes a map from node id to the replacement: a sequence or channel for a source, a function or
channel for a sink. The graph keeps its shape, so only the two ends differ:

```lisp
(flow greet
  (names (flow/source (list "ann" "bob")))
  (loud  (flow/map (lambda (s) (.ToUpper s))) :in names)
  (show  (flow/sink println) :in loud))

(define saved (atom '()))

(define under-test
  (flow/with-fixture greet
    {'names (list "test")
     'show  (lambda (s) (swap! saved cons s))}))

(get (get (get under-test :nodes) 'names) :fn)
;=> ("test")
(empty? (flow/diff greet under-test))
;=> true
```

Nothing has run: the replaced flow is data, and starting it is the interpreter's job. The same can be done a node at a
time with `flow/replace-node`, which takes a descriptor, or just the function a stage runs, as in
`(flow/replace-node g 'save-batch collect)`.

## Mistakes

The forms are read when they are expanded, so a slip in the clauses is reported with the line it is on. The graph is
checked as soon as it is built, and every error is listed on a line of its own:

```lisp
(flow broken
  (lines (flow/source (list 1 2)))
  (parse (flow/map inc) :in liens)
  (show  (flow/sink println) :in parse))
;error> flow broken: node parse: input "liens" is not a node; did you mean "lines"? (<input>:3)
```

A clause that is no kind of clause, or a node clause without its descriptor, is refused before anything is built:

```text
(flow g 5)
flow g (<input>:1): unknown clause 5: a clause is (defaults :key value ...), (on-error id ...), ...
```

## In the editor

The language server reads `flow` and `pipeline` forms from the text, without running them, so a flow can be drawn and
checked while it is being written. In VS Code (see [editor setup](editor-setup.md)):

- **Show graph** appears above each form. It opens the graph beside the editor, drawn as the
  [Mermaid](flow-render.md) diagram that `flow/->mermaid` makes, and redraws as you type. Clicking a node puts the
  cursor on its clause.
- **Problems** the graph would be refused for are marked on the clause or reference at fault: an input that is not a
  node (with the closest id), a repeated id, a node with too many or too few inputs, an output nobody reads, a cycle,
  a port the producer does not offer, or a stage that does not exist. The mistakes are the ones listed under
  Mistakes above, found before anything is evaluated; they can be turned off with the `flow` kind of
  `lispish.diagnostics.severity`.
- **Hover** on a node id shows what kind of node it is, what it reads and what reads it. **Go to definition** on an id
  after `:in` goes to the node's clause, and completion after `:in` offers the ids of the flow.
- The **outline** lists each flow with its nodes.

What the editor draws is what is written, so a node whose descriptor is not a `flow/` or `ch/` call is drawn as an
unknown node, a subflow is one node, and a graph built with `flow/add-node` and the other functions is not seen, as
only the forms are read. The ids of a pipeline's steps are made as the `pipeline` macro makes them.

## Running a flow

`(flow/start graph)` checks the graph, makes a channel for each edge, starts every node, and gives the running flow. A
running flow is a map: `:kind` is `:running-flow`, `:graph` is the graph you gave, `:flat` is the graph with its
subflows inlined (which is what runs), and `:name` is the graph's name, or the `:name` given to `start`. The other
keys are the state that the functions below use, so pass the whole value to them.

`flow/wait` gives a task for the end of the flow. It does not throw: the value is `:completed`, `:stopped` or `:failed`.

```lisp
(define (shout s) (.ToUpper s))

(flow greeting
  (names (flow/source (list "ann" "bob")))
  (loud  (flow/map shout) :in names)
  (show  (flow/sink println) :in loud))

(define running (flow/start greeting))
(await (flow/wait running))
;out> ANN
;out> BOB
;=> :completed
(flow/status running)
;=> :completed
```

`(flow/run graph)` is `start`, `wait` and `result` in one, and gives a task for the result. A source is a channel
(taken from, and left open unless `:close-source true`), a sequence (pulled as fast as the flow takes it, so it may be
endless), a function of no arguments that gives the next item and `nil` to end, or a `ChannelReader` or
`IAsyncEnumerable`. A sink that is a channel is not closed unless `:close-sink true`, so to collect results give the
flow a channel and read it:

```lisp
(define out (chan 10))

(define total
  (flow/run
   (flow sums
     (defaults :buffer 4)
     (numbers (flow/source (range 1 6)))
     (square  (flow/map (lambda (x) (* x x)) :parallel 2) :in numbers)
     (results (flow/sink out :close-sink true) :in square))))

(await total)
(await (ch/into #() out))
;=> #(1 4 9 16 25)
```

### When a node fails

A node that raises an error is handled by its policy: `:retry n` calls again, up to `n` more times, after the
`:backoff`, and then `:on-error` (or `:then`) says what to do with the item. `:fail-flow`, the default, ends the flow: every
node is cancelled, every channel is closed with the error, `flow/wait` gives `:failed`, `flow/error` gives the first
error and `flow/errors` all of them, and `flow/result` throws it. The error is a `FlowFailed`, with `Node`, `Item`,
`Attempts` and `Cause` (the exception the node raised).

```lisp
(define (halve x) (if (odd? x) (raise-error "odd") (/ x 2)))

(define sinking
  (flow halving
    (numbers (flow/source (list 2 4 5 6)))
    (half    (flow/map halve) :in numbers)
    (show    (flow/sink println) :in half)))

(define failed (flow/start sinking))
(await (flow/wait failed))
;=> :failed
(.Node (flow/error failed))
;=> half
(.Item (flow/error failed))
;=> 5
```

`:skip` drops the item, and counts the error. `:dead-letter` puts a map `{:node id :value item :error exception}` on the
graph's `:dead-letter`, a channel or the id of a sink of the flow, and carries on:

```lisp
(define dead (chan 10))
(define (halve x) (if (odd? x) (raise-error "odd") (/ x 2)))

(define lenient
  (flow lenient
    (defaults :on-error :dead-letter :dead-letter dead)
    (numbers (flow/source (list 2 4 5 6)))
    (half    (flow/map halve) :in numbers)
    (show    (flow/sink println) :in half)))

(await (flow/run lenient))
;out> 1
;out> 2
;out> 3
;=> {}
(get (poll! dead) :value)
;=> 5
```

### Pause, drain and stop

`flow/pause` stops the flow starting new work: sources stop pulling, and a worker finishes the item it is on, puts the
result, and starts no other until `flow/resume`. Buffers keep their items. `flow/drain` closes the sources and lets
what is in flight flow out to the sinks; a channel that was a source is left open, and what is still in it is not
read. `flow/stop` ends the flow now: workers are cancelled at their next wait, the items in the channels are discarded,
and the channels of the flow are closed. Each gives a task for the end status (`pause` and `resume` for the status they
leave).

```lisp
(define inbox (chan 10))
(define seen (chan 10))
(define live
  (flow/start
   (flow live
     (inbox-source (flow/source inbox))
     (keep (flow/sink seen :close-sink true) :in inbox-source))))

(await (flow/pause live))
;=> :paused
(await (chan-put inbox "one"))
(await (chan-put inbox "two"))
(poll! seen)
;=> nil
(await (flow/resume live))
;=> :running
(await (chan-take seen))
;=> "one"
(await (chan-take seen))
;=> "two"
(await (flow/drain live))
;=> :completed
```

A full buffer holds the producer back, so a slow sink slows the source down to its speed; the size is the edge's
`:buffer`, else the producer's, else the `:buffer` of the graph's `:defaults` (16).

A running flow also reports counters, gauges and durations to .NET metrics: see [flow metrics](flow-metrics.md).

### What inspection reads

`flow/inspect` is built on two functions that read the counters of a running flow:
`(flow/%node-stats running)` is a map from node id (the ids of the flattened graph, so `outer/inner` inside a subflow)
to `{:kind :op :state :workers :in :out :dropped :errors :last-error}`, and `(flow/%edge-stats running)` is a vector, in
the order of the renderers, of `{:from :port :to :into :buffer :overflow :depth :cap :pending-puts :pending-takes
:closed :error :in :out :dropped}`.

## Watching a flow

`(flow/inspect running)` gives a snapshot of a running flow: a plain map that you can keep, compare, print, and give to
`flow/->ascii`, `flow/->mermaid`, `flow/->dot` and `flow/->svg`, which draw each node in its state and each edge with its
queue. Its keys are `:name`, `:id`, `:status`, `:at` (milliseconds since the epoch), `:graph`, `:order`, `:nodes` (a map
from node id to `:state`, `:workers`, `:in`, `:out`, `:dropped`, `:rate`, `:errors` and `:last-error`), `:edges` (a vector,
with `:depth`, `:cap` and the pending puts and takes of each) and `:diagnosis`. `:rate` is `{:in :out}` in items per second
over the last five seconds.

`(flow/why-stuck running)` says what holds a flow up, by looking at one snapshot. Here a slow stage holds back the
source behind it:

```lisp
(define-async (wait-for pred) (while (not (pred)) (<! (timeout 5))))
(define gate (promise-chan))
(define inbox (chan 10))
(define live
  (flow/start
   (flow watched
     (defaults :buffer 1)
     (inbox-source (flow/source inbox))
     (work (flow/map (async-lambda (x) (<! gate) x)) :in inbox-source)
     (keep (flow/sink (lambda (x) x)) :in work))))

(await (onto-chan! inbox (range 6) :keep-open))
(await (wait-for (lambda () (= :running (get (get (get (flow/inspect live) :nodes) 'work) :state)))))
(await (wait-for (lambda () (= :blocked-on-put (get (get (get (flow/inspect live) :nodes) 'inbox-source) :state)))))

(get (flow/inspect live) :status)
;=> :running
(get (get (get (flow/inspect live) :nodes) 'work) :workers)
;=> #(1 1)
(get (flow/why-stuck live) :stuck?)
;=> true
(get (flow/why-stuck live) :bottleneck)
;=> work
(get (flow/why-stuck live) :reason)
;=> :slow-consumer
(get (flow/why-stuck live) :chain)
;=> #(inbox-source work)
(get (flow/why-stuck live) :explanation)
;=> "inbox-source is blocked putting to work (1/1), work is the slowest: 1 of 1 workers busy"
(get (get (flow/inspect live) :diagnosis) :bottleneck)
;=> work

(define last-status (atom nil))
(define unsubscribe (flow/subscribe live (lambda (snapshot) (reset! last-status (get snapshot :status))) :every 50))
(close! gate)
(close! inbox)
(await (flow/wait live))
(await (wait-for (lambda () (= :completed (deref last-status)))))
(deref last-status)
;=> :completed
(unsubscribe)
```

The reasons are `:failed` (the node that failed first), `:paused`, `:slow-consumer` (a stage that is busy with every worker
while its producers wait), `:blocked-sink` (the same for a sink or `:each`), `:unbalanced-input` (a merge that waits on
another input) and `:starved` (a source that nothing feeds). A flow under load is blocked now and then, so a screen should
show a diagnosis only when two snapshots in a row give it.

Evaluating a running flow shows its current snapshot, as a diagram. To keep one up to date, `(watch running)` shows it,
and shows it again every half second (`:every ms`) in the same place: the docs page and the playground replace the
earlier picture, and a terminal that can draw images deletes it and draws the new one. It stops when the flow ends, after
showing the end, or when you call `(stop-watch handle)` on what `watch` gave.

```lisp no-run
(define handle (watch live :every 250))
(await (flow/drain live))
(stop-watch handle)
```

`watch` is built on `(flow/subscribe running f :every ms)`, which calls `f` with a snapshot now and at each interval, and once more with
the snapshot of the end (the last lines of the first example), and gives a function that unsubscribes. It may be called from any
thread, and nothing is done for a flow that nobody subscribes to.

A flow that runs under the [debugger](debugging.md#debugging-flows) is shown in its *Flows* scope, with its nodes, edges and diagnosis, and its state is sent as events a tool can draw.
