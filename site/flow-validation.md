# Checking a flow graph

Lispish checks a [flow graph](flow-spec.md) for mistakes such as a missing input or a cycle. The `flow` and `pipeline`
forms check as soon as they build, and so do `flow/start` and the [transforms](flow-transforms.md).

For a graph you build by hand, call the check yourself. `(flow/validate graph)` returns a vector of problems.
`(flow/check graph)` returns the graph, or throws `FlowInvalid`. Its message is one line that lists the errors,
separated by `;`. Its `.Problems` holds each one as data.

An output nobody reads is often caused by a misspelt input. While an input names no node, the message leaves out
unread outputs. `.Problems` still holds them.

```lisp
(defn add [(graph :type Map) (id :type Symbol) (descriptor :type Map) & refs] :returns Map
  (flow/append-node graph id (flow/node descriptor refs {:id id})))

(def g
  (-> (flow/graph 'demo)
      (add 'numbers (flow/source (list 1 2 3)))
      (add 'double (flow/map (fn [(x :type Integer)] (* x 2))) 'numbers)))

(map (fn [p] (get p :code)) (flow/validate g))
;=> (:unread-output)

(def typo (add g 'save (flow/sink println) 'doubel))
(get (second (flow/validate typo)) :message)
;=> "flow demo: node save: input \"doubel\" is not a node; did you mean \"double\"?"

(flow/check g)
;error> flow demo: node double: output is not read; connect it or end it with a sink
```

## Problems

A problem is a map for tools and people.

| Key | Holds |
|---|---|
| `:code` | a keyword from the [tables below](#codes) |
| `:node` | the node id, or `nil` for the whole graph. Inside a subflow it's `outer/inner` |
| `:message` | the text, starting `flow name: node id:` |
| `:detail` | the message without that start |
| `:loc` | `"file:line"`, or `nil` |
| `:data` | a map of facts about the problem |
| `:level` | `:error` or `:warning` |

All problems are collected at once. Problems with the whole graph come first, then those of each node in order.
`flow/check` and `flow/start` ignore warnings.

A suggestion such as `did you mean` appears when an id is within two edits of the one you wrote.

## Codes

These are found by checking a whole graph.

| Code | When |
|---|---|
| `:duplicate-id` | an id is listed twice in `:order` |
| `:bad-order` | `:order` and `:nodes` hold different ids |
| `:unknown-kind` | the kind or stage operation isn't known |
| `:unbound-input` | an edge reads a node that doesn't exist |
| `:port-not-offered` | an edge names a port the producer lacks, omits a needed one, or reads a node with no output |
| `:input-arity` | the wrong number of inputs |
| `:cycle` | the edges form a loop. Feedback isn't allowed |
| `:unread-output` | an output or a split port has no reader |
| `:mult-no-taps` | a mult has no reader |
| `:bad-option` | an option the node doesn't take, a bad value, or one output read twice by a node |
| `:missing-fn` | a node has no function, source, sink or inner graph |
| `:dead-letter-no-destination` | `:dead-letter` is used but `:defaults` names no destination |
| `:bad-subflow` | a wrong subflow port or open end |
| `:merge-one-input` | warning: a merge of one input |
| `:topic-not-read` | warning: a declared pub topic has no reader |

Cycles are found within one graph, where a subflow counts as one node. Its inner graph is checked too.

### Mistakes that throw at once

These make a graph impossible to build, so the call that meets them throws `FlowInvalid`.

| Code | When |
|---|---|
| `:duplicate-id` | two nodes have one id |
| `:reserved-id` | an id is `defaults`, `on-error` or `flow`, or contains `/` |
| `:bad-id` | an id isn't a symbol |
| `:bad-reference` | a malformed input reference |
| `:not-startable` | `flow/start` on a graph with open ends |

A malformed clause of the `flow` or `pipeline` form is reported with its line, as
[Mistakes](flows.md#mistakes) shows.
