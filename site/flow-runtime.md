# How a running flow behaves

This page gives the exact rules of a flow that `flow/start` has started. [Running a flow](flows-running.md) shows how to
use one.

`flow/start` checks the graph, inlines its subflows, makes a channel for each edge and starts every node. It returns a
running flow.

```lisp
(flow halving
  (numbers (flow/source (list 2 4 5)))
  (half    (flow/map (lambda (x) (if (odd? x) (raise-error "odd") (/ x 2)))) :in numbers)
  (show    (flow/sink (lambda (x) x)) :in half))

(define running (flow/start halving))
(await (flow/wait running))
;=> :failed

(define error (flow/error running))
(list (.Node error) (.Item error) (.Attempts error))
;=> (half 5 1)
```

## Status

| `flow/status` | Meaning |
|---|---|
| `:running` | started |
| `:paused` | no worker starts a new item |
| `:draining` | `flow/drain` was called and nodes are still working |
| `:completed` | every branch ended without a failure |
| `:stopped` | `flow/stop` ended it |
| `:failed` | a node failed with `:fail-flow` |

`flow/wait`, `flow/drain` and `flow/stop` return tasks for the final status, and never throw. `flow/pause` and
`flow/resume` return a task for the status they leave.

`flow/error` returns the first `FlowFailed`, and `flow/errors` returns all of them. `flow/result` waits and throws the
first if the flow failed. Otherwise it returns a map from each sink or `each` node to the value its task returned, which
is usually empty.

Drain resumes a paused flow. Stop works on a paused one. A running call is allowed to return, but its result is
discarded.

## Policies

A *policy* is what a node does when its function throws: `:retry`, `:backoff` and `:on-error`. For each setting, the
first of these that has it wins:

1. the node's own options, which `(on-error id ...)` also writes to
2. the first matching rule in the graph's `:policies`
3. the graph's `:defaults`, for `:on-error`
4. no retries, no wait and `:fail-flow`

A rule in `:policies` calls the action `:then`. Add rules with [`flow/add-policy`](flow-transforms.md#adding-policies).

`:retry n` allows `n` more attempts. `:backoff` is in milliseconds, or a map such as
`{:initial 100 :factor 2 :max 5000}` for a growing wait.

`:skip` drops the item. `:dead-letter` puts `{:node id :value item :error exception}` on the dead-letter destination, and
the node waits if that's full. A destination that's a sink reads these as well as its own input, and ends after the other
sinks.

A `:drop-if` that throws follows the node's action, without retries. A source, a `distinct` node's `:by` function and the
key function of a `pub` have no policy, so their errors fail the flow.

## When a flow fails

The failed node's state becomes `:failed`, the other nodes are cancelled as `flow/stop` cancels them, and every channel
the flow made is closed with the error. Channels you gave the flow are left open.

The first failure wins. The status becomes `:failed` once every sink and `each` node has ended, so a snapshot taken
before then still says `:running`.

## How an end travels

A node that has read all of its input closes its outputs, after the items in them. A `batch` first emits what it holds.

An end also travels backward, when your code closes a sink channel. The node that was putting to it ends and closes its
own input, and so on up to the source.

```lisp
(define out (chan 1))
(close! out)

(flow ignored
  (numbers (flow/source (range 0 1000)))
  (keep    (flow/sink out) :in numbers))

(define running (flow/start ignored))
(await (flow/wait running))
;=> :completed
```

- A `merge` closes all of its inputs.
- A `split` carries on when one of its port channels is closed. It drops the items for that port and counts them in its
  [`:dropped`](flow-snapshots.md). It ends when every port is closed.
- A `mult` or `pub` keeps taking and dropping items after its last reader has ended.

Sources are stopped once every sink and `each` node has ended.

## Order and buffers

With `:ordered true`, the default, a stage with several workers emits results in input order, so a slow item holds back
those behind it. With `:ordered false` it emits them as they finish. The results of one `mapcat` call stay together in
order either way.

`each` and sinks with `:parallel` have no order. A `merge` keeps the order within each input only. `batch` and `distinct`
keep order.

An edge's buffer is its own `:buffer`, else the producer's, else the graph's default, else 16. `:overflow` is chosen the
same way, and a buffer of 0 always blocks. A `split` has one size for all its ports: that of its first edge that sets
one, else its own.

`flow/pause` holds a source before it pulls and a worker before it calls its function. Buffers keep their items.
