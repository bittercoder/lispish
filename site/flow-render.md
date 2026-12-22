# Drawing a flow

A [flow graph](flow-spec.md) is plain data, so it can be drawn without running it. `flow/->ascii`, `flow/->mermaid` and
`flow/->dot` each take a graph, or a snapshot of one that says what each node is doing, and give text, as does `flow/->svg`,
which draws the picture itself. They only read the
data, so the same graph always gives the same text, whatever order a map happens to keep its entries in. The text never
ends with a newline.

The examples build their graphs with `flow/append-node`, as in the specification, using the small function `add`, which
each example defines again so that it runs by itself.

## Showing a graph

A graph is displayable, so evaluating one draws it where the output can show a diagram (this page does), and gives
its ASCII text where it cannot. Its display has three forms: the ASCII text, the Mermaid diagram (`text/vnd.mermaid`) and
the SVG picture (`image/svg+xml`). A page draws the Mermaid, and a terminal that can show images draws the SVG, with
nothing installed (see [showing more than text](displayables-terminal.md)):

```lisp
(define (add graph id descriptor & refs)
  (flow/append-node graph id (flow/node descriptor refs {:id id})))
(define (identity-fn x) x)

(define orders
  (-> (flow/graph 'orders-etl)
      (add 'orders-queue (flow/source (list 1 2 3)))
      (add 'parse-order (flow/map identity-fn :parallel 4) 'orders-queue)
      (add 'valid? (flow/filter identity-fn) 'parse-order)
      (add 'batch (flow/batch 100) 'valid?)
      (add 'save-batch (flow/each identity-fn) 'batch)))

orders
;=> orders-queue (source) --> parse-order (map x4) --> valid? (filter) --> batch (batch 100) --> save-batch (each)
```

## One graph, every way

The same graph in each form that is supported. `flow/->ascii` is the text a terminal shows, `flow/->mermaid` a diagram
for a page, `flow/->dot` the input of Graphviz and `flow/->svg` the picture itself. Each is described below.

```lisp
(define (add graph id descriptor & refs)
  (flow/append-node graph id (flow/node descriptor refs {:id id})))
(define (identity-fn x) x)

(define orders
  (-> (flow/graph 'orders)
      (add 'queue (flow/source (list 1 2 3)))
      (add 'parse (flow/map identity-fn :parallel 2) 'queue)
      (add 'save (flow/each identity-fn) 'parse)))

(println (flow/->ascii orders))
;out> queue (source) --> parse (map x2) --> save (each)
(println (flow/->mermaid orders))
;out> flowchart LR
;out>   n_queue(["<b>queue</b><br/><i>source</i>"])
;out>   n_parse["<b>parse</b><br/><i>map x2</i>"]
;out>   n_save["<b>save</b><br/><i>each</i>"]
;out>   n_queue --> n_parse
;out>   n_parse --> n_save
;out>   classDef idle fill:#eee,stroke:#999,color:#333
;out>   classDef running fill:#cfe8ff,stroke:#2b7bd6,color:#123
;out>   classDef blocked fill:#ffe9b3,stroke:#d69a00,color:#432
;out>   classDef failed fill:#ffc9c9,stroke:#d62b2b,color:#400
;out>   classDef done fill:#d4f2d4,stroke:#2b9a2b,color:#042
(println (flow/->dot orders))
;out> digraph "orders" {
;out>   rankdir=LR;
;out>   node [shape=box];
;out>   "queue" [label="queue\nsource" shape=ellipse];
;out>   "parse" [label="parse\nmap x2" shape=box];
;out>   "save" [label="save\neach" shape=box];
;out>   "queue" -> "parse";
;out>   "parse" -> "save";
;out> }
(.StartsWith (flow/->svg orders) "<svg ")
;=> true
(show-mermaid (flow/->mermaid orders))
```

The last line draws the diagram on this page, and `(display "image/svg+xml" (flow/->svg orders))` draws the SVG.

## ASCII

A graph that is one chain is a single line. A graph that branches is a block for each node, in an order where a node
comes after those that feed it, with a line for each edge out of it. A port is in brackets, and a buffer that is not the
default follows the consumer:

```lisp
(define (add graph id descriptor & refs)
  (flow/append-node graph id (flow/node descriptor refs {:id id})))
(define (identity-fn x) x)

(define triage
  (-> (flow/graph 'triage)
      (add 'tickets (flow/source identity-fn))
      (add 'route (flow/split identity-fn :ports #(:urgent :normal :spam)) 'tickets)
      (add 'enrich (flow/map identity-fn :parallel 4) '#(route :normal))
      (add 'all (flow/merge) '#(route :urgent) '(enrich :buffer 10 :slide))
      (add 'store (flow/sink identity-fn) 'all)
      (add 'drop-spam (flow/each identity-fn) '#(route :spam))))

(println (flow/->ascii triage))
;out> tickets (source)
;out>   --> route
;out> route (split :urgent :normal :spam)
;out>   [:normal] --> enrich
;out>   [:urgent] --> all
;out>   [:spam] --> drop-spam
;out> enrich (map x4)
;out>   --> all [slide 10]
;out> all (merge)
;out>   --> store
;out> store (sink)
;out> drop-spam (each)
```

## Mermaid

`flow/->mermaid` gives a left to right [Mermaid](https://mermaid.js.org) flowchart. A source is a stadium, a stage a box,
a split or pub a diamond, a merge a circle, a mult a hexagon and a sink a box with double sides. `show-mermaid` draws the text
here:

```lisp
(define (add graph id descriptor & refs)
  (flow/append-node graph id (flow/node descriptor refs {:id id})))
(define (identity-fn x) x)

(define triage
  (-> (flow/graph 'triage)
      (add 'tickets (flow/source identity-fn))
      (add 'route (flow/split identity-fn :ports #(:urgent :normal :spam)) 'tickets)
      (add 'enrich (flow/map identity-fn :parallel 4) '#(route :normal))
      (add 'all (flow/merge) '#(route :urgent) '(enrich :buffer 10 :slide))
      (add 'store (flow/sink identity-fn) 'all)
      (add 'drop-spam (flow/each identity-fn) '#(route :spam))))

(show-mermaid (flow/->mermaid triage))
```

The text of it is:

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

The id of a node in the diagram is its id with `n_` before it and every character that is not a letter or a digit
changed, so `valid?` is `n_valid_q`. Two ids that come out the same are told apart in node order, with `_2`, `_3` and so on.
A user interface that draws a running flow can work out the same ids from the graph, and change the class of a node by
them: the five `classDef` lines are always there for it.

```lisp
(define (add graph id descriptor & refs)
  (flow/append-node graph id (flow/node descriptor refs {:id id})))
(define (identity-fn x) x)

(define orders
  (-> (flow/graph 'orders-etl)
      (add 'orders-queue (flow/source (list 1 2 3)))
      (add 'parse-order (flow/map identity-fn :parallel 4) 'orders-queue)
      (add 'valid? (flow/filter identity-fn) 'parse-order)
      (add 'batch (flow/batch 100) 'valid?)
      (add 'save-batch (flow/each identity-fn) 'batch)))

(flow/mermaid-id 'valid?)
;=> "n_valid_q"
(flow/mermaid-id 'a->b)
;=> "n_a__tob"
(get (flow/mermaid-ids orders) 'save-batch)
;=> "n_save_batch"
```

Labels are escaped so that quotes, brackets and the like are drawn as written.

## Graphviz

`flow/->dot` gives a Graphviz `digraph`, with a `subgraph` cluster for a subflow:

```lisp
(define (add graph id descriptor & refs)
  (flow/append-node graph id (flow/node descriptor refs {:id id})))
(define (identity-fn x) x)

(define orders
  (-> (flow/graph 'orders-etl)
      (add 'orders-queue (flow/source (list 1 2 3)))
      (add 'parse-order (flow/map identity-fn :parallel 4) 'orders-queue)
      (add 'valid? (flow/filter identity-fn) 'parse-order)
      (add 'batch (flow/batch 100) 'valid?)
      (add 'save-batch (flow/each identity-fn) 'batch)))

(println (flow/->dot orders))
;out> digraph "orders-etl" {
;out>   rankdir=LR;
;out>   node [shape=box];
;out>   "orders-queue" [label="orders-queue\nsource" shape=ellipse];
;out>   "parse-order" [label="parse-order\nmap x4" shape=box];
;out>   "valid?" [label="valid?\nfilter" shape=box];
;out>   "batch" [label="batch\nbatch 100" shape=box];
;out>   "save-batch" [label="save-batch\neach" shape=box];
;out>   "orders-queue" -> "parse-order";
;out>   "parse-order" -> "valid?";
;out>   "valid?" -> "batch";
;out>   "batch" -> "save-batch";
;out> }
```

## SVG

`flow/->svg` draws the graph itself as a standalone SVG document, with a `viewBox`, left to right, with no script and no
style sheet, so any viewer shows it as it is and the terminal can draw it with no tool at all. The same graph always gives the
same text.

A node goes in a layer by the longest path to it, so that every edge goes to the right (an edge that closes a cycle bends
back below the graph). The nodes of a layer are put in the order that brings each near those it is joined to, and the nodes of
a subflow stay together inside a box with its name. A node has the shape of its kind: a source is a stadium, a stage a rounded
box, a split or pub a diamond, a merge a circle, a mult a hexagon and a sink a box with a double border. It has its name, in
the second line what it does, and a badge, such as `x4`, where it runs in parallel. An edge is a curve with an arrowhead, and
the port and buffer it has are written beside it; an edge that skips layers has them just before its arrow.

A snapshot fills each node with the colour of its state (idle, running, blocked, failed or done, which is also its class
beside `node`) and writes the occupancy of each edge, with a bar of how full a bounded one is.

The option `:theme` is `:light` (the default) or `:dark`, which change the colours, all of which are written out in the
picture:

```lisp
(define (add graph id descriptor & refs)
  (flow/append-node graph id (flow/node descriptor refs {:id id})))
(define (identity-fn x) x)

(define orders
  (-> (flow/graph 'orders-etl)
      (add 'orders-queue (flow/source (list 1 2 3)))
      (add 'parse-order (flow/map identity-fn :parallel 4) 'orders-queue)
      (add 'save-batch (flow/each identity-fn) 'parse-order)))

(.StartsWith (flow/->svg orders) "<svg ")
;=> true
(.Contains (flow/->svg orders :theme :dark) "#0d1117")
;=> true
(.Contains (flow/->svg orders) "orders-queue")
;=> true
```

`(display "image/svg+xml" (flow/->svg orders))` shows it by itself, as an image where the output can draw one.

## Docstrings

A node with a [docstring](flows.md#saying-what-each-part-is-for) has its first sentence under its words, in as many as
three short lines in Mermaid and Graphviz. Graphviz and SVG also have the whole docstring as the tooltip of the node, which
shows when the pointer rests on it. A node without one is drawn as before.

```lisp
(flow tidy
  "Reads the orders and prints the valid ones."
  (lines "Where the orders come from." (flow/source (list "a,1" "oops")))
  (valid "Keeps an order that has a count. Anything else is dropped."
         (flow/filter (lambda (line) (.Contains line ","))) :in lines)
  (show  (flow/sink println) :in valid))

(show-mermaid (flow/->mermaid tidy))
```

## Subflows

A subflow is a cluster around its inner nodes, which are drawn with their full ids, `outer/inner`. An edge into the subflow
goes to the inner node that its input port names, and an edge out of it starts from the inner node of its output port:

```lisp
(define (add graph id descriptor & refs)
  (flow/append-node graph id (flow/node descriptor refs {:id id})))
(define (identity-fn x) x)

(define enrichment
  (-> (flow/graph 'enrichment :inputs {:in 'lookup} :outputs {:out 'normalise})
      (add 'lookup (flow/map identity-fn :parallel 8))
      (add 'normalise (flow/map identity-fn) 'lookup)))

(define with-enrichment
  (-> (flow/graph 'with-enrichment)
      (add 'tickets (flow/source identity-fn))
      (add 'enrich (flow/subflow enrichment) 'tickets)
      (add 'store (flow/sink identity-fn) 'enrich)))

(show-mermaid (flow/->mermaid with-enrichment))
(println (flow/->ascii with-enrichment))
;out> tickets (source) --> enrich/lookup (map x8) --> enrich/normalise (map) --> store (sink)
```

## With a state

Given a snapshot, as `flow/inspect` of a flow gives, the renderers add what each node is doing: a class on each node of
the Mermaid (`idle`, `running`, `blocked`, `failed` or `done`), its colour in the DOT, and in ASCII its state and counts.
A key under the picture says what the colours are. An edge is labelled with how full it is, `depth/cap`, and `*` for a buffer without a limit. A node and an edge that the snapshot does not
mention are drawn as idle and without a count.

```lisp
(define (add graph id descriptor & refs)
  (flow/append-node graph id (flow/node descriptor refs {:id id})))
(define (identity-fn x) x)

(define orders
  (-> (flow/graph 'orders-etl)
      (add 'orders-queue (flow/source (list 1 2 3)))
      (add 'parse-order (flow/map identity-fn :parallel 4) 'orders-queue)
      (add 'valid? (flow/filter identity-fn) 'parse-order)
      (add 'batch (flow/batch 100) 'valid?)
      (add 'save-batch (flow/each identity-fn) 'batch)))

(define snapshot
  {:name 'orders-etl :status :running :at 0 :graph orders
   :nodes {'orders-queue {:state :running :workers #(1 1) :in 0 :out 12}
           'parse-order {:state :running :workers #(2 4) :in 12 :out 10}
           'valid? {:state :blocked-on-put :workers #(1 1) :in 10 :out 6}}
   :edges #({:from 'parse-order :port nil :to 'valid? :depth 3 :cap 16})})

(println (flow/->ascii snapshot))
;out> orders-queue (source) [running 1/1 in=0 out=12] --> parse-order (map x4) [running 2/4 in=12 out=10] --(3/16)--> valid? (filter) [blocked-on-put 1/1 in=10 out=6] --> batch (batch 100) --> save-batch (each)
(show-mermaid (flow/->mermaid snapshot))
```

A snapshot is drawn with a key, a box titled *State* that shows each colour with what it says (in a column before the flow
in Mermaid, and in a row under the picture in SVG): idle (not
started), running (working), blocked (waiting to put or take), failed (ended with an error) and done (finished). The
Mermaid, DOT and SVG forms all have it. A graph that is not a snapshot has no states to explain, so it has none. To leave it
out, as for a picture that is part of a larger one, give `:key false` after the graph:

```lisp no-run
(flow/->mermaid snapshot :key false)
(flow/->dot snapshot :key false)
(flow/->svg snapshot :key false :theme :dark)
```

