# Drawing a flow

A [flow graph](flows.md) is plain data, so you can draw it without running it. `flow/->ascii`, `flow/->mermaid`,
`flow/->dot` and `flow/->svg` each take a graph, or a [snapshot](flow-snapshots.md) of a running one, and return text.

## Showing a graph

A graph is [displayable](displayables.md), so evaluating one draws it. It has three forms: the ASCII text, a Mermaid
diagram and an SVG picture.

This page draws the Mermaid. A terminal that shows images [draws the SVG](displayables-terminal.md), and plain output gets
the text.

```lisp
(defn parse [(line :type String)] line)
(defn save [(batch :type (List String))] batch)

(flow orders
  (queue  (flow/source (list "a" "b")))
  (parsed (flow/map parse :parallel 4) :in queue)
  (batch  (flow/batch 100) :in parsed)
  (store  (flow/each save) :in batch))

orders
;=> queue (source) --> parsed (map x4) --> batch (batch 100) --> store (each)
```

A graph that branches is drawn as a block for each node, with a line for each edge out of it.

```lisp
(defn urgent? [ticket] (if (> ticket 1) :urgent :normal))

(flow triage
  (tickets (flow/source (list 1 2 3)))
  (route   (flow/split urgent? :ports [:urgent :normal]) :in tickets)
  (enrich  (flow/map inc :parallel 4) :in [route :normal])
  (all     (flow/merge) :in [route :urgent] (enrich :buffer 10 :slide))
  (store   (flow/sink println) :in all))

(println (flow/->ascii triage))
;out> tickets (source)
;out>   --> route
;out> route (split :urgent :normal)
;out>   [:normal] --> enrich
;out>   [:urgent] --> all
;out> enrich (map x4)
;out>   --> all [slide 10]
;out> all (merge)
;out>   --> store
;out> store (sink)

(show-mermaid (flow/->mermaid triage))
```

## One graph, every way

`flow/->ascii` suits a terminal, `flow/->mermaid` a [Mermaid](https://mermaid.js.org) diagram, `flow/->dot` Graphviz, and
`flow/->svg` a picture that needs no other tool. The [format reference](flow-formats.md) gives the exact rules.

```lisp
(flow pair
  (xs (flow/source (list 1 2)))
  (zs (flow/sink println) :in xs))

(println (flow/->ascii pair))
;out> xs (source) --> zs (sink)
(println (flow/->mermaid pair))
;out> flowchart LR
;out>   n_xs(["<b>xs</b><br/><i>source</i>"])
;out>   n_zs[["<b>zs</b><br/><i>sink</i>"]]
;out>   n_xs --> n_zs
;out>   classDef idle fill:#eee,stroke:#999,color:#333
;out>   classDef running fill:#cfe8ff,stroke:#2b7bd6,color:#123
;out>   classDef blocked fill:#ffe9b3,stroke:#d69a00,color:#432
;out>   classDef failed fill:#ffc9c9,stroke:#d62b2b,color:#400
;out>   classDef done fill:#d4f2d4,stroke:#2b9a2b,color:#042
(println (flow/->dot pair))
;out> digraph "pair" {
;out>   rankdir=LR;
;out>   node [shape=box];
;out>   "xs" [label="xs\nsource" shape=ellipse];
;out>   "zs" [label="zs\nsink" shape=box3d];
;out>   "xs" -> "zs";
;out> }
(.StartsWith (flow/->svg pair) "<svg ")
;=> true
(.Contains (flow/->svg pair :theme :dark) "#0d1117")
;=> true
```

`(display "image/svg+xml" (flow/->svg pair))` shows the picture by itself.

## Subflows and docstrings

A [subflow](flows.md#subflows) is a box around its inner nodes. ASCII names them `outer/inner`.

```lisp
(flow enrichment
  (:inputs  {:in lookup})
  (:outputs {:out clean})
  (lookup (flow/map inc))
  (clean  (flow/map dec) :in lookup))

(flow with-enrichment
  (numbers (flow/source (list 1 2)))
  (enrich  (flow/subflow enrichment) :in numbers)
  (show    (flow/sink println) :in enrich))

(println (flow/->ascii with-enrichment))
;out> numbers (source) --> enrich/lookup (map) --> enrich/clean (map) --> show (sink)

(show-mermaid (flow/->mermaid with-enrichment))
```

### Docstrings

Mermaid and Graphviz show the first sentence of a node's [docstring](flows.md#saying-what-each-part-is-for) under its
words, in up to three short lines. Graphviz and SVG show the whole docstring as a tooltip.

```lisp
(flow tidy
  (lines "Where the orders come from." (flow/source (list "a,1" "oops")))
  (show  (flow/sink println) :in lines))

(show-mermaid (flow/->mermaid tidy))
```

## With a state

Given a [snapshot](flows-watching.md), the renderers show what each node is doing. The diagrams color each node, ASCII
writes its state and counts, and each edge shows how full it is.

The colors are: idle (not started), running (working), blocked (waiting to put or take), failed (ended with an error) and
done (finished).

```lisp
(flow pair
  (xs (flow/source (list 1 2)))
  (zs (flow/sink (fn [x] x)) :in xs))

(def running (flow/start pair))
(await (flow/wait running))
(def snapshot (flow/inspect running))

(println (flow/->ascii snapshot))
;out> xs (source) [done 0/1 in=2 out=2] --(0/16)--> zs (sink) [done 0/1 in=2 out=0]
(show-mermaid (flow/->mermaid snapshot))
```

Mermaid, Graphviz and SVG add a key to the colors. To leave it out, as for a picture inside a larger one, pass
`:key false`.

```lisp no-run
(flow/->mermaid snapshot :key false)
(flow/->dot snapshot :key false)
(flow/->svg snapshot :key false :theme :dark)
```
