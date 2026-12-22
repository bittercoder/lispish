# Flow snapshots

A *snapshot* is a map that describes a flow at one moment. `(flow/inspect x)` returns one for a running flow, or for a
graph that isn't running. [Watching a running flow](flows-watching.md) shows how to use them.

```lisp
(flow greeting
  (names (flow/source (list "ann" "bob")))
  (show  (flow/sink (lambda (s) s)) :in names))

(define idle (flow/inspect greeting))

(list (get idle :status) (get idle :id))
;=> (:created nil)
(get (get (get idle :nodes) 'show) :state)
;=> :idle
```

A graph that isn't running has the status `:created`, no edges, and idle nodes with zero counts.

## Keys

| Key | Holds |
|---|---|
| `:name`, `:id` | the flow's name, and the number of this run |
| `:status` | the [status](flow-runtime.md#status), or `:created` |
| `:at` | milliseconds since the Unix epoch |
| `:graph` | the graph as you gave it |
| `:order` | the ids of the nodes that run, with subflows inlined |
| `:nodes` | a map from id to node counters |
| `:edges` | a vector with a map for each edge |
| `:diagnosis` | `{:bottleneck :reason}`, or `nil` when not stuck |

The counters are read one by one while the flow runs, so their totals may not balance.

A node has these keys:

| Key | Holds |
|---|---|
| `:kind`, `:op` | what the node is |
| `:state` | see [Node states](#node-states) |
| `:workers` | `#(busy total)` |
| `:in`, `:out` | items taken and put since the start. A source's `:in` counts what it pulled |
| `:dropped` | items dropped |
| `:errors`, `:last-error` | failed attempts, and `{:at :message :item :attempt}` or `nil` |
| `:rate` | `{:in :out}`, items per second |

An edge has `:from`, `:port`, `:to`, `:into`, `:buffer` and `:overflow` as written. It also has `:depth`, `:cap`,
`:pending-puts`, `:pending-takes`, `:closed`, `:error`, `:in`, `:out` and `:dropped`. `:cap` is `nil` without a limit.

## Node states

The first of these that applies is the state:

| State | When |
|---|---|
| `:failed` | the node failed the flow |
| `:done` | its outputs are closed, or the flow has ended |
| `:idle` | the flow is paused or not started |
| `:running` | a worker is calling the function |
| `:blocked-on-put` | it's waiting to put |
| `:blocked-on-take` | it's waiting to take |
| `:running` | otherwise |

A rate covers the last 5 seconds. It's worked out from earlier calls of `flow/inspect` on the same flow, so the first
snapshot shows `0.0`.

## Why a flow is stuck

`(flow/why-stuck x)` takes a running flow or a snapshot. It returns `:stuck?`, `:bottleneck`, `:reason`, `:chain` and
`:explanation`. The [reasons are listed here](flows-watching.md#finding-what-holds-a-flow-up).

It applies these rules in order:

1. A node has failed: `:failed`, naming the one that failed first.
2. The flow is paused: `:paused`.
3. A node is blocked putting. It follows the longest chain of such nodes to its end, which is the bottleneck.
4. No node is running or blocked putting, and a source is blocked taking: `:starved`.
5. Otherwise `:stuck?` is `false` and the other keys are `nil`.

At the end of a chain, a working sink or `each` node gives `:blocked-sink`. A merge waiting to take gives
`:unbalanced-input`. Anything else gives `:slow-consumer`.

A completed or stopped flow isn't stuck.

## Subscribers and displays

`(flow/subscribe running f :every ms)` calls `f` with snapshots, one call at a time, from a process of its own. The
interval is 500 milliseconds by default. A flow that has already ended gets one call.

An `f` that throws ends its own subscription. The function that `flow/subscribe` returns can be called more than once.

A running flow is [displayable](displayables.md). Evaluating one shows its current snapshot.
