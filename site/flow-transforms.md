# Rules of flow transforms

A transform takes a [flow graph](flow-spec.md) and returns a new one. This page gives the exact rules of each.
[Changing and testing flows](flows-changing.md) shows how to use them.

Every transform [checks its result](flow-validation.md), so it never returns a graph that `flow/start` would refuse for
its shape. A change that passes through an invalid graph has to be one step, which is why `flow/reconnect` exists.

```lisp
(flow chain
  (xs (flow/source (list 1 2)))
  (a  (flow/map inc) :in xs)
  (zs (flow/sink println) :in a))

(flow/disconnect chain 'xs 'a)
;error> flow chain: node a: a stage takes exactly 1 input, got 0
```

A running flow can't be edited. Transform the graph and start a new flow.

## Adding and replacing

`(flow/add-node graph id descriptor :in ref...)` adds a node last. `:label`, `:loc` and `:form` can follow the
references.

`(flow/replace-node graph id replacement)` keeps the node's place, inputs and readers.

- A **descriptor** replaces the node. The label and location stay, but the docstring and source form don't.
- **Anything else** replaces only `:fn`: a function, or a channel or sequence for a source.

`(flow/with-fixture graph {id replacement ...})` calls `replace-node` for each entry.

## Removing and rewiring

`(flow/remove-node graph id)` refuses a node that is still read, with the code `:has-consumers`. With `:splice true`, its
readers read what it read, and keep their edge options.

Splicing needs one input and one unnamed output. A source, sink, split, pub, mult or subflow can't be spliced, and throws
`:cannot-splice`.

`(flow/connect graph ref id)` adds an edge into `id`, and refuses one that's already there. `(flow/disconnect graph ref
id)` removes an edge. `(flow/reconnect graph ref id new-ref)` reads `new-ref` in place of `ref`, in the same position.

An unknown id throws `:unknown-node`. An edge that isn't there throws `:no-such-edge`.

## Comparing

`(flow/diff a b)` returns a map of what changed. Empty parts are left out, so `(empty? (flow/diff g g))` is `true`.

```text
{:nodes {:added [ids] :removed [ids] :changed {id {key [old new]}}}
 :edges {:added [[from port to]] :removed [...]}
 :defaults [old new]
 :policies [old new]}
```

A node's `:fn` and `:loc` aren't compared. Its `:in` is named only when edge options or edge order changed.

`(flow/diff-summary diff)` returns the difference as lines of text.

`(flow/outline graph)` returns `[id kind inputs]` for each node. The kind of a stage is its operation, such as `:map`.

## Inlining

`(flow/inline graph id...)` replaces the named subflow nodes with their contents. With no ids, it inlines every subflow
at any depth, so ids can be `enrich/inner/lookup`.

Edges into the subflow go to the inner node of the port they named, and keep their options. Its readers read the inner
node of the output port. The inner `:defaults` become options of the inner nodes, and the inner policies are added to the
outer ones.

A node that isn't a subflow throws `:not-subflow`.

## Adding policies

`(flow/add-policy graph match option...)` adds a [failure rule](flow-runtime.md#policies) for several nodes. `match` is
`:all`, a kind, a stage operation or a set of ids. The options are `:retry`, `:backoff` and `:then`.

```lisp
(flow pair
  (xs (flow/source (list 1 2)))
  (ys (flow/map inc) :in xs)
  (zs (flow/sink println) :in ys))

(get (first (expect Seq (get (flow/add-policy pair :map :retry 3) :policies))) :retry)
;=> 3
(flow/add-policy pair 'ys :retry 3)
;error> flow pair: a policy's :match must be :all, a kind, a stage op or a set of ids, got ys
```
