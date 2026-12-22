# Channel functions

These are the functions and forms for [channels](channels.md). The [reference](reference/index.md) has the definition of
each.

## The functions

| Function | What it does |
|----------|--------------|
| `(chan)`, `(chan n)`, `(chan n :drop)`, `(chan n :slide)`, `(promise-chan)` | creates a channel |
| `(chan? x)` | returns `true` for a channel |
| `(chan-take ch)` | returns a task for the next value, or `nil` once closed and empty |
| `(chan-put ch value)` | returns a task for the put: `true` once accepted, `false` if closed |
| `(<! ch)`, `(>! ch value)` | `(await (chan-take ch))`, `(await (chan-put ch value))` |
| `(offer! ch value)`, `(poll! ch)` | puts or takes without waiting |
| `(close! ch)`, `(close! ch error)` | closes the channel |
| `(go body...)` | runs the body as an async function and returns its task |
| `(timeout ms)` | creates a channel that closes after `ms` milliseconds |
| `(to-chan coll)`, `(onto-chan! ch coll [:keep-open])`, `(doseq-chan (x ch) body...)` | works with collections |
| `(select clause...)` | runs the clause of the first channel operation that's ready |
| `(alts ops :priority :default)` | the task behind `select`, for `#(value channel)` |
| `(chan-info ch)` | returns the state of a channel as a map |
| `(forward ch pid :tell :on-error :on-close)` | starts a pump that sends the channel's values to `pid` |
| `(stop-forward pump)` | stops a pump |
| `(mailbox->chan tags size)` | in a process, creates a channel of its tagged messages |

Use `chan-take` and `chan-put` when you need the tasks themselves, for example to wait for several at once.

## Looking inside

`(chan-info ch)` returns a map describing a channel. Its keys are `:kind`, `:capacity`, `:count` (the number of
buffered values), `:pending-puts`, `:pending-takes`, `:closed?`, `:error`, and the totals `:in`, `:out` and `:dropped`.

```lisp
(define ch (chan 2 :slide))
(doseq (x '(1 2 3)) (offer! ch x))
(let (info (chan-info ch))
  (list (get info :kind) (get info :count) (get info :in) (get info :dropped)))
;=> (:sliding 2 3 1)
```

## Limits

A channel can have at most 1,024 puts and 1,024 takes waiting. One more throws an error. Reaching the limit usually
means that nothing is taking from the channel, or nothing is putting to it.
