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
