# Running a flow

`flow/start` starts a [flow](flows.md). It checks the graph, makes a channel for each edge and starts every node. It
returns a *running flow*, which you pass to the other functions on this page.

```lisp
(defn shout [(s :type String)] (.ToUpper s))

(flow greeting
  (names (flow/source (list "ann" "bob")))
  (loud  (flow/map shout) :in names)
  (show  (flow/sink println) :in loud))

(def running (flow/start greeting))
(await (flow/wait running))
;out> ANN
;out> BOB
;=> :completed
(flow/status running)
;=> :completed
```

`flow/wait` returns a task for the end of the flow. The task never throws. Its value is `:completed`, `:stopped` or
`:failed`.

A running flow takes its name from the graph. Pass `:name` to `flow/start` to choose another.

## Sources and sinks

`(flow/source x)` reads from `x`, which can be:

- a channel, which is left open unless you pass `:close-source true`
- a sequence, read only as fast as the flow takes it, so it can be endless
- a function of no arguments that returns the next item, or `nil` to end
- a `ChannelReader` or an `IAsyncEnumerable`

`(flow/sink x)` calls `x` for each item, or puts each item on `x` if it's a channel. The flow closes that channel only if
you pass `:close-sink true`.

`(flow/run graph)` starts a flow, waits for it and returns a task for its result. To collect the output, give a sink a
channel and read it.

```lisp
(def out (chan 10))

(def total
  (flow/run
   (flow sums
     (defaults :buffer 4)
     (numbers (flow/source (range 1 6)))
     (square  (flow/map (fn [x] (* x x)) :parallel 2) :in numbers)
     (results (flow/sink out :close-sink true) :in square))))

(await total)
(await (ch/into [] out))
;=> [1 4 9 16 25]
```

A flow that fails or is stopped doesn't close its sink channels, even with `:close-sink true`. Code that reads such a
channel to the end waits forever, so check `flow/wait` too.

### Buffers

A full buffer holds the producer back, unless its `:overflow` is `:slide` or `:drop`. An edge's size is its own `:buffer`,
or else the producer's, or else the one in `defaults`. Without any of these it's 16.

## When a node fails

A flow can fail while nothing is waiting for it. Lispish then writes the error to standard error, with the node's line.
It does so about a second after the failure, or when your script ends. Waiting for the flow with `flow/result` or
`flow/wait`, or looking at it with `flow/status` or `flow/error`, stops that report.

A node whose function throws follows its *policy*. It first retries up to `:retry` times, waiting `:backoff` before each.
Then `:on-error` (written `:then` in an `on-error` clause) says what happens to the item.

The default, `:fail-flow`, ends the flow. Every node is cancelled and every channel the flow made is closed with the
error.

```lisp
(defn halve [(x :type Integer)] (if (odd? x) (raise-error "odd") (/ x 2)))

(def failed
  (flow/start
   (flow halving
     (numbers (flow/source (list 2 4 5 6)))
     (half    (flow/map halve) :in numbers)
     (show    (flow/sink (fn [x] x)) :in half))))

(await (flow/wait failed))
;=> :failed
(.Node (flow/error failed))
;=> half
(.Item (flow/error failed))
;=> 5
```

`flow/error` returns the first failure and `flow/errors` returns all of them. `flow/result` and `flow/run` throw it. It's
a `FlowFailed`, with `Node`, `Item`, `Attempts` and `Cause`.

`:skip` drops the item and counts the error. `:dead-letter` puts `{:node id :value item :error exception}` on the graph's
`:dead-letter`, then carries on. That's a channel, or the id of a sink that then receives these too.

```lisp
(def dead (chan 10))
(defn halve [(x :type Integer)] (if (odd? x) (raise-error "odd") (/ x 2)))

(flow lenient
  (defaults :on-error :dead-letter :dead-letter dead)
  (numbers (flow/source (list 2 4 5 6)))
  (half    (flow/map halve) :in numbers)
  (show    (flow/sink println) :in half))

(await (flow/run lenient))
;out> 1
;out> 2
;out> 3
;=> {}
(get (poll! dead) :value)
;=> 5
```

A policy doesn't cover a source, a `distinct` node's `:by` function or a `pub` node's key function. An error in one of
those fails the flow at once. For `distinct` and `pub`, `Node` names the sink that the error reached.

## Pause, drain and stop

`flow/pause` stops the flow starting new work. Each worker finishes the item it's on, and buffers keep theirs.
`flow/resume` carries on.

`flow/drain` closes the sources and lets the items in flight reach the sinks. A source channel is left open, and the flow
stops reading it.

`flow/stop` ends the flow now. Workers are cancelled at their next wait, and the items in the channels are discarded.

```lisp
(def inbox (chan 10))
(def seen (chan 10))
(def live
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

Each of the four returns a task for a status. For `drain` and `stop` it's the status the flow ends with.

A running flow also reports [metrics](flow-metrics.md) to .NET. To see inside it, [watch it](flows-watching.md).
