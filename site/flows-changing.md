# Changing and testing flows

A [flow](flows.md) graph is a value. To change one, you make a new graph from it with a `flow/` function. The old graph
stays as it was.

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

`flow/outline` returns each node's id, operation and inputs. Every change is checked. One that would break the graph
throws.

## Editing nodes and edges

`flow/connect`, `flow/disconnect` and `flow/reconnect` change one edge. `flow/replace-node` swaps a node in place.
`flow/remove-node` refuses a node that something still reads, unless `:splice true` joins its neighbours.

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

`flow/inline` replaces a [subflow](flows.md#subflows) with its nodes. They get ids such as `enrich/lookup`.

```lisp
(flow enrichment
  (:inputs  {:in lookup})
  (:outputs {:out tidy})
  (lookup (flow/map inc))
  (tidy   (flow/map dec) :in lookup))

(flow orders
  (src (flow/source (list 1 2)))
  (enrich (flow/subflow enrichment) :in src)
  (out (flow/sink println) :in enrich))

(flow/outline (flow/inline orders))
;=> #(#(src :source #()) #(enrich/lookup :map #(src)) #(enrich/tidy :map #(enrich/lookup)) #(out :sink #(enrich/tidy)))
```

## Comparing graphs

`flow/diff` returns the differences between two graphs as data. `flow/diff-summary` turns that into text.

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
(empty? (flow/diff pair (flow/replace-node pair 'ys dec)))
;=> true
```

The last result is `true` because `flow/diff` doesn't compare the functions that nodes run.

## Testing with the ends swapped

`flow/with-fixture` swaps nodes for test doubles. It takes a map from node id to a replacement: a sequence or channel for
a source, a function or channel for a sink. The rest of the graph is the one you'll run for real.

```lisp
(flow greet
  (names (flow/source (list "ann" "bob")))
  (loud  (flow/map (lambda (s) (.ToUpper s))) :in names)
  (show  (flow/sink println) :in loud))

(define saved (atom '()))

(define under-test
  (flow/with-fixture greet
    {'names (list "test")
     'show  (lambda (s) (swap! saved (lambda (names) (cons s names))))}))

(await (flow/run under-test))
(deref saved)
;=> ("TEST")
```

`flow/replace-node` does the same for one node. Its replacement is a descriptor, or only the function the node runs.
