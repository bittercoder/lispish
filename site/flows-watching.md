# Watching a running flow

`(flow/inspect running)` returns a *snapshot* of a [running flow](flows-running.md): a map that says what each node is
doing and how full each edge is.

```lisp
(flow greeting
  (names (flow/source (list "ann" "bob")))
  (show  (flow/sink (lambda (s) s)) :in names))

(define running (flow/start greeting))
(await (flow/wait running))

(define snapshot (flow/inspect running))
(get snapshot :status)
;=> :completed
(get (get (get snapshot :nodes) 'show) :in)
;=> 2
```

A snapshot is plain data, so you can keep it, compare it or [draw it](flow-render.md#with-a-state). These are its main
keys:

| Key | Holds |
|---|---|
| `:status` | `:running`, `:paused`, `:draining`, `:completed`, `:stopped` or `:failed` |
| `:nodes` | by node id: `:state`, `:workers`, `:in`, `:out`, `:dropped`, `:rate`, `:errors`, `:last-error` |
| `:edges` | for each edge: `:from`, `:to`, `:depth`, `:cap`, `:pending-puts`, `:pending-takes` |
| `:diagnosis` | `:bottleneck` and `:reason`, or `nil` when the flow isn't stuck |

`:rate` is `{:in :out}` in items per second over the last five seconds. It's worked out from your earlier calls, so the
first snapshot shows `0.0`. The [specification](flow-spec.md#inspection) lists every key.

## Finding what holds a flow up

`(flow/why-stuck running)` looks at one snapshot and explains what's blocking. Here a gate holds up the `work` node, which
holds up the source behind it.

```lisp
(define-async (wait-for pred) (while (not (pred)) (<! (timeout 5))))
(define gate (promise-chan))
(define inbox (chan 10))
(define live
  (flow/start
   (flow watched
     (defaults :buffer 1)
     (inbox-source (flow/source inbox))
     (work (flow/map (async-lambda (x) (<! gate) x)) :in inbox-source)
     (keep (flow/sink (lambda (x) x)) :in work))))

(await (onto-chan! inbox (range 6) :keep-open))
(await (wait-for (lambda () (= :running (get (get (get (flow/inspect live) :nodes) 'work) :state)))))
(await (wait-for (lambda () (= :blocked-on-put (get (get (get (flow/inspect live) :nodes) 'inbox-source) :state)))))

(define why (flow/why-stuck live))
(get why :bottleneck)
;=> work
(get why :reason)
;=> :slow-consumer
(get why :chain)
;=> #(inbox-source work)
(get why :explanation)
;=> "inbox-source is blocked putting to work (1/1), work is the slowest: 1 of 1 workers busy"
(close! gate)
(close! inbox)
(await (flow/wait live))
;=> :completed
```

The result also has `:stuck?`: `true` here. `:reason` is one of these:

| Reason | What it means |
|---|---|
| `:slow-consumer` | A stage can't keep up. Its producers wait |
| `:blocked-sink` | A sink or `each` node is still working. Its producers wait |
| `:unbalanced-input` | A merge is waiting on another input |
| `:starved` | Nothing is reaching a source |
| `:paused` | The flow is paused |
| `:failed` | A node failed |

A busy flow is often blocked for a moment. In a screen of your own, show a diagnosis only when two snapshots in a row
have it.

## Keeping a view up to date

`(watch running)` shows a diagram of the flow and replaces it every 500 milliseconds, or every `:every` milliseconds. It
stops when the flow ends, after showing the final state. A plain script can't replace output, so it prints each drawing as
text.

To stop sooner, pass what `watch` returned to `stop-watch`.

```lisp no-run
(define handle (watch running :every 250))
(stop-watch handle)
```

`(flow/subscribe running f :every ms)` calls `f` with a snapshot now, at each interval and once when the flow ends. It
returns a function that unsubscribes.

```lisp
(flow greeting
  (names (flow/source (list "ann" "bob")))
  (show  (flow/sink (lambda (s) s)) :in names))

(define running (flow/start greeting))
(await (flow/wait running))

(define last-status (chan 1))
(flow/subscribe running (lambda (snapshot) (offer! last-status (get snapshot :status))))
(await (chan-take last-status))
;=> :completed
```

Outside your program, the [debugger](debugging-flows.md), the [live flows panel](live-flows.md) and the
[web host](web.md#watching-flows) can watch a flow too.
