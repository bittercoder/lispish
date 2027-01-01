# Flows and pipelines

A [flow](flows-overview.md) describes how values move through steps: where they come from, what's done to them and where
they go. The `flow` and `pipeline` forms write one down as data and check it. They don't start it, which is what
[running a flow](flows-running.md) is for.

## The flow form

`(flow name clause...)` defines `name` as a *graph* and returns it. A node clause is written `(id descriptor :in ref...)`.

The *descriptor* says what the node does, with a `flow/` function such as `(flow/map f :parallel 4)`. The references
after `:in` say which nodes it reads. A source reads nothing, so it has no `:in`.

```lisp
(defn parse-order [(line :type String)] (vector line (count line)))
(defn valid? [(fields :type (Tuple String Integer))] (> (second fields) 3))

(flow orders
  (lines   (flow/source (list "a,1" "b,2" "oops")))
  (parse   (flow/map parse-order :parallel 4) :in lines)
  (checked (flow/filter valid?) :in parse)
  (show    (flow/sink println) :in checked))

(get orders :order)
;=> [lines parse checked show]
(get (get (get orders :nodes) 'parse) :opts)
;=> {:parallel 4}
(get (get (get orders :nodes) 'parse) :form)
;=> (flow/map parse-order :parallel 4)
```

The arguments of a descriptor are evaluated when the flow is defined. The source above holds its list but hasn't read
it. Each node also records its form and its line, as `:form` and `:loc`, for tools to show.

### Saying what each part is for

A flow and its nodes can each have a docstring. A flow's docstring goes after its name. A node's docstring goes between
its id and its descriptor.

```lisp
(flow tidy
  "Reads the orders and prints the valid ones."
  (lines "Where the orders come from." (flow/source (list "a,1" "oops")))
  (valid "Keeps an order that has a count." (flow/filter (fn [line] (.Contains line ","))) :in lines)
  (show  (flow/sink println) :in valid))

(get tidy :doc)
;=> "Reads the orders and prints the valid ones."
(get (get (get tidy :nodes) 'valid) :doc)
;=> "Keeps an order that has a count."
```

[Diagrams](flow-render.md#docstrings) show the first sentence, so make it say what the node does. In a descriptor or a
pipeline step, pass the docstring as an option: `(flow/sink println :doc "Prints each one.")`.

A flow has the type `Flow`. Write it on a function's parameter when the function takes a flow:

```lisp
(flow greet
  (names (flow/source (list "Ada")))
  (show  (flow/sink println) :in names))

(defn nodes-of [(f :type Flow)] :returns Any
  (:order f))

(nodes-of greet)   ;=> [names show]
```

A `pipeline` has the same type.

## Inputs and other clauses

An input reference is usually an id. `[id :port]` reads one output of a node that has several, and a list adds options
to the edge, as in `(id :buffer 10 :slide)`.

```lisp
(defn urgent? [x] (> x 100))
(defn classify [x] (if (urgent? x) :urgent :normal))

(flow triage
  (defaults :buffer 64 :on-error :skip)
  (numbers (flow/source (list 1 200 3)))
  (route   (flow/split classify :ports [:urgent :normal]) :in numbers)
  (slow    (flow/map inc :parallel 2) :in [route :normal])
  (all     (flow/merge) :in [route :urgent] (slow :buffer 10 :slide))
  (done    (flow/sink println) :in all)
  (on-error slow :retry 3 :backoff 200 :then :skip))

(= (get triage :defaults) {:buffer 64 :on-error :skip})
;=> true
(= (get (get (get triage :nodes) 'slow) :opts) {:parallel 2 :retry 3 :backoff 200 :on-error :skip})
;=> true
```

`(defaults :key value ...)` sets options for the whole graph: `:buffer`, `:overflow`, `:on-error`, `:dead-letter`,
`:parallel` and `:ordered`. A flow has at most one.

`(on-error id :retry n :backoff b :then action)` sets how one node [handles a failure](flows-running.md#when-a-node-fails).
It can go anywhere in the form.

### Subflows

A graph with open ends can be a node in another graph. `(:inputs {port id})` and `(:outputs {port id})` name the open
ends, and `flow/subflow` embeds the graph.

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

A graph with open ends can't be started on its own. To feed a particular input port, write `(id :into :port)`.

## Pipelines

`(pipeline name source step...)` defines a flow that's one line, where each node reads the one before. A step is written
as in a `->>` chain of [`ch/` stages](channel-stages.md), without the channel. The `flow/` names work too.

```lisp
(defn fetch-links [page] (list page page))
(defn keep? [link] true)
(def pages (list "a" "b"))

(pipeline crawl
  pages
  (ch/mapcat fetch-links :parallel 8)
  (ch/filter keep?)
  (ch/batch 100)
  (ch/each println))

(get crawl :order)
;=> [pages fetch-links keep? batch println]
```

The steps can be `map`, `filter`, `mapcat`, `batch`, `distinct`, `each` and `sink`. `ch/take`, `ch/reduce` and `ch/into`
aren't flow stages. To branch, use `flow`.

### Node ids

A step's id is the name of its function. A step with a lambda, or with no function, is named after its operation. The
source is named `source` unless it's a symbol.

A repeated name gets `-2`, `-3` and so on. An `:id` in a step overrides the name.

```lisp
(pipeline numbers-out
  (list 1 2 3)
  (ch/map (fn [x] (* x 2)))
  (ch/map (fn [x] (+ x 1)) :id bump)
  (ch/map (fn [x] (- x 1)))
  (ch/sink println))

(get numbers-out :order)
;=> [source map bump map-2 println]
```

### Pipelines inside a flow

A `(pipeline source step...)` clause adds a line of nodes to a flow. `(pipeline :in ref step...)` continues from a node.

```lisp
(defn kind-of [x] (if (> x 1) :big :small))

(flow mixed
  (numbers (flow/source (list 1 2 3)))
  (route   (flow/split kind-of :ports [:big :small]) :in numbers)
  (pipeline :in [route :big] (ch/map inc) (ch/each println))
  (little  (flow/sink println) :in [route :small]))

(get mixed :order)
;=> [numbers route inc println little]
```

## Mistakes

The graph is checked as soon as it's built. One error report marks every problem where you wrote it. It offers the
node name you probably meant.

```lisp
(flow broken
  (lines (flow/source (list 1 2)))
  (parse (flow/map inc) :in liens)
  (show  (flow/sink println) :in parse))
;error> flow broken: node parse: input "liens" is not a node; did you mean "lines"?
```

A malformed clause is refused before anything is built.

```text
(flow g 5)
error: Invalid flow
  ┌─ input:1:9
  │
1 │ (flow g 5)
  │         ^ unknown clause 5
```

## In the editor

The language server reads `flow` and `pipeline` forms without running them. In VS Code (see
[editor setup](editor-setup.md)) you get:

- **Show graph** above each form. It draws the graph beside the editor and redraws as you type. Click a node to go to its
  clause.
- **Problems** on the clause or reference at fault, such as a missing input, a cycle or an output nobody reads. The
  `flow` kind of `lispish.diagnostics.severity` turns them off.
- **Hover** on a node id to see its kind, what it reads and what reads it.
- **Go to definition** and **completion** for ids after `:in`.
- An **outline** that lists each flow with its nodes.

The editor only sees what's written in the form. A node whose descriptor isn't a `flow/` or `ch/` call is drawn as
unknown, and a subflow is drawn as one node. Changes made with [functions such as `flow/add-node`](flows-changing.md)
aren't drawn.
