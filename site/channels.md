# Channels

A channel passes values between tasks and [processes](processes.md), like a channel in Clojure's core.async. One side
puts values on the channel and the other takes them off.

`(chan)` creates a channel. `(>! ch value)` puts a value on it and `(<! ch)` takes one. A channel made this way has no
buffer, so a put waits until something takes the value.

Waiting doesn't block the thread. You can use `>!` and `<!` wherever you can use [`await`](async.md): in
`define-async`, `async-lambda`, a `go` block or a process.

Any number of processes can share a channel. A channel is a value, so you can send it to a process or capture it in
one.

```lisp
(define ch (chan))

(go (>! ch "hello"))

(define-async (reader)
  (<! ch))

(await (reader))
;=> "hello"
```

`(go body...)` runs the body as an async function and returns its task. Use `await` to wait for the task.

## Buffers

A buffer lets a put finish before anything takes the value.

| Form | When no take is waiting, a put |
|------|--------------------------------|
| `(chan)` | waits for one |
| `(chan n)` | adds to a buffer of `n` values, and waits if it's full |
| `(chan n :drop)` | adds to the buffer, and drops the new value if it's full |
| `(chan n :slide)` | adds to the buffer, and drops the oldest value if it's full |

`(promise-chan)` holds one value: the first one put on it. Every take returns that value, and later puts are ignored.

```lisp
(define dropping (chan 2 :drop))
(define sliding (chan 2 :slide))

(doseq (x '(1 2 3))
  (offer! dropping x)
  (offer! sliding x))

(list (poll! dropping) (poll! dropping) (poll! sliding) (poll! sliding))
;=> (1 2 2 3)
```

## Without waiting

`(offer! ch value)` puts a value only if it can do so without waiting. It returns `true` if it did.

`(poll! ch)` takes a value only if one is ready. It returns the value, or `nil`.

```lisp
(define ch (chan 1))
(list (offer! ch :a) (offer! ch :b) (poll! ch) (poll! ch))
;=> (true false :a nil)
```

## nil and closing

A channel never holds `nil`, and putting `nil` on one is an error. A take returns `nil` when the channel is closed and
empty.

`(close! ch)` closes a channel. You can still take the values it holds, but a put returns `false`.

```lisp
(define ch (chan 2))
(offer! ch 1)
(close! ch)

(define-async (read-all)
  (list (<! ch) (<! ch) (>! ch 2)))

(await (read-all))
;=> (1 nil false)
```

You can also close a channel with an error: `(close! ch error)`, where `error` is an exception or a message. Once the
remaining values have been taken, each take throws that error. Catch it with `try`, as you would any error from an
`await`.

```lisp
(define ch (chan 2))
(offer! ch 1)
(close! ch (new System.InvalidOperationException "gave up"))

(define-async (read-all)
  (let (first (<! ch))
    (list first (try (<! ch) (catch System.InvalidOperationException e (.Message e))))))

(await (read-all))
;=> (1 "gave up")
```

## Loops and collections

`(doseq-chan (x ch) body...)` evaluates the body for each value until the channel is closed.

`(to-chan coll)` creates a channel holding the items of a collection.

`(onto-chan! ch coll)` puts the items of a collection on a channel you already have, then closes it. Pass `:keep-open`
to leave it open. `onto-chan!` returns a task, and the task's result is `true` once every item has been accepted.

```lisp
(define-async (total ch)
  (let (sum (atom 0))
    (doseq-chan (x ch)
      (swap! sum (lambda (n) (+ n x))))
    (deref sum)))

(await (total (to-chan '(1 2 3 4))))
;=> 10
```

## Timeouts

`(timeout ms)` creates a channel that closes after `ms` milliseconds. A take from it waits that long and returns `nil`.

```lisp
(define-async (wait-a-little)
  (<! (timeout 10))
  :done)

(await (wait-a-little))
;=> :done
```

## In processes

A process waits on a channel the same way it waits for a message, and other processes run in the meantime.

The [sharing check](process-sharing.md) treats a channel as immutable. You can pass one to `spawn`, capture it or send
it.

```lisp
(define lines (chan))
(define done (chan 3))

(define worker
  (spawn (async-lambda ()
           (doseq-chan (line lines)
             (>! done (str line "!"))))))

(await (go (doseq (x '("a" "b" "c")) (>! lines x))
           (close! lines)))
(await (wait-exit worker))
(list (poll! done) (poll! done) (poll! done))
;=> ("a!" "b!" "c!")
```

## Between channels and mailboxes

A mailbox and a channel are both queues. `forward` moves values from a channel to a mailbox, and `mailbox->chan` moves
messages from a mailbox to a channel.

### From a channel to a mailbox

`(forward ch pid)` starts a pump and returns its pid. A pump is a process that takes each value from the channel and
sends it to `pid`. It's linked to the process that starts it.

The pump ends with the reason `:normal` when any of these happens:

- the channel is closed
- the target process ends
- the process that started the pump ends, for any reason
- you call `(stop-forward pump)`

After it ends, it takes nothing more from the channel.

With `:tell true`, values are sent with `tell`, so a [server](servers.md) receives them in a `tell` clause.

```lisp
(define lines (chan 3))
(define printer
  (spawn (async-lambda ()
           (receive "a" (println "got a")
                    (after 1000 nil))
           (receive "b" (println "got b")
                    (after 1000 nil)))))

(define pump (forward lines printer))
(await (onto-chan! lines '("a" "b")))
(await (wait-exit printer))
(await (wait-exit pump))
;out> got a
;out> got b
;=> :normal
```

If the channel is closed with an error, the target receives `(:channel-error ch message)` and the pump ends.

With `:on-error :exit`, the pump ends with the reason `(:channel-error message)` instead. It's linked to the process
that started it, so that process ends too.

With `:on-close true`, the target receives `(:channel-closed ch)` when the channel closes without an error.

### From a mailbox to a channel

`(mailbox->chan tags size)` creates a channel that receives the current process's messages as they arrive. You call it
inside a process. It lets `select` wait for a channel and the mailbox at the same time.

A message has a tag if it is that keyword, or a list that starts with it. `tags` is a keyword or a collection of
keywords. To take every message, leave it out, or pass `nil` if you want to give a size.

The channel holds `size` messages, 16 by default. A message stays in the mailbox for `receive` if the channel is full,
or if the message has none of the tags. The channel is closed when the process ends.

```lisp
(define work (chan))
(define ready (chan 1))
(define worker
  (spawn (async-lambda ()
           (let (control (mailbox->chan :stop))
             (>! ready :ready)
             (println (select ((<! work) job (list :job job))
                              ((<! control) m (list :told m))))
             (println (select ((<! work) job (list :job job))
                              ((<! control) m (list :told m))))))))

(await (go (<! ready)))
(await (go (>! work 7)))
(send worker (list :stop :now))
(await (wait-exit worker))
;out> (:job 7)
;out> (:told (:stop :now))
;=> :normal
```

Messages that are already in the mailbox and have a tag go on the channel first, in order.

Tags are data and can't be a function, because the sender checks them as it sends the message.

### Asking with a channel

You can send a channel in a message, so a request can carry the channel for its answer. The sender then takes the
answer from that channel and doesn't need `call`. With `select`, it can wait for several answers, or for an answer and
a timeout.

```lisp
(sharing-check :strict)
(defserver numbers
  (init () 0)
  (tell (list :next reply) n (do (>! reply (+ n 1)) (noreply (+ n 1)))))

(define server (spawn numbers))
(define reply (chan 2))
(tell server (list :next reply))
(tell server (list :next reply))
(await (go (list (<! reply) (<! reply))))
;=> (1 2)
```

### A pool of workers on one channel

Processes that take from the same channel share the work, and each value goes to only one of them. A supervisor can
restart a worker that crashes, which keeps the pool going.

The job a worker was doing when it crashed is lost. If a job matters, keep a record of it until it's done.

```lisp
(define jobs (chan 4))
(define done (chan 10))

(define-async (pool-worker id)
  (doseq-chan (job jobs)
    (>! done (* job job))))

(define pool
  (spawn supervisor :one-for-one
         (list (transient (child :w1 pool-worker 1))
               (transient (child :w2 pool-worker 2)))))

(await (onto-chan! jobs '(1 2 3 4 5 6)))
(await (go (sort (list (<! done) (<! done) (<! done) (<! done) (<! done) (<! done)))))
;=> (1 4 9 16 25 36)
```

## Choosing between channels

`select` waits for the first of several channel operations to be ready, runs that clause and returns its result.

A clause is `(test binding body...)`:

- The test is `(<! ch)`, or only the channel, to take a value. It's `(>! ch value)` to put one.
- For a take, the binding is the value taken, or `nil` if the channel is closed and empty.
- For a put, the binding is `true` if the value was accepted and `false` if the channel was closed.
- Write the binding as `(value channel)` to get the channel too.

Exactly one clause runs. The other operations are withdrawn, so their values are neither taken nor put. Like `<!`,
`select` awaits.

```lisp
(define results (chan))
(define errors (chan))

(go (<! (timeout 10)) (>! results 42))

(await (go (select ((<! results) v (list :result v))
                   ((<! errors) e (list :error e)))))
;=> (:result 42)
```

A timeout is an ordinary clause. A `(:default body...)` clause runs at once if no operation is ready.

If several operations are ready, `select` chooses one at random. Pass `:priority` as the first argument to try the
clauses in order.

```lisp
(define quiet (chan))

(list (await (go (select ((<! quiet) v v)
                         ((timeout 20) _ :timed-out))))
      (await (go (select ((<! quiet) v v)
                         (:default :nothing-yet)))))
;=> (:timed-out :nothing-yet)
```



```lisp
(define a (chan 1))
(define b (chan 1))
(offer! a :a)
(offer! b :b)
(await (go (select :priority
                   ((<! b) v v)
                   ((<! a) v v))))
;=> :b
```

A clause can also put a value, so a producer can give up on a slow consumer. Both sides of an unbuffered channel can
use `select`.

```lisp
(define pipe (chan))
(define cancel (chan))

(define producer (go (select ((>! pipe :hello) ok (if ok :sent :refused))
                             ((<! cancel) _ :cancelled))))
(define consumer (go (select ((<! pipe) (v ch) v))))
(list (await producer) (await consumer))
;=> (:sent :hello)
```

`select` is built on `alts`. `(alts ops ...)` returns a task whose result is the vector `#(value channel)`.

`ops` is a list or vector. Each item is a channel to take from, or a `#(channel value)` pair to put. With
`:priority true`, earlier items are preferred. With `:default v`, the result is `#(v :default)` if nothing is ready.

```lisp
(define c (chan 1))
(offer! c 7)
(await (alts (list c) :default :empty))
;=> #(7 #<chan fixed 1>)
```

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

## Known limits

When a process ends, every `chan-take`, `chan-put`, `alts` or `select` it started is withdrawn. That includes `<!` and
`>!`. It doesn't matter how the process ends: exit, kill, a crash or a linked exit.

A withdrawn operation leaves the channel's queue, so it can't swallow a later value, and the pending counts in
`chan-info` go down. If a take had already received a value when the process ended, that value is lost, as a message
sent to the process would be.

A task created in a process is cancelled when the process ends, even if another process holds it. Share the channel,
not the task. The .NET adapters use their own cancellation tokens.

`mailbox->chan` matches tags only. It doesn't match patterns.
