# Channels

A channel carries values between tasks and [processes](processes.md), as in Clojure's core.async. A producer puts
values on it and a consumer takes them off, and the channel decides who waits. Several processes can put and take on
one channel, and it is a value that can be sent to a process or captured by one.

`(chan)` makes a channel with no buffer, so a put waits for a take, and the value is handed over directly. `(<! ch)`
takes a value and `(>! ch value)` puts one. Both wait without blocking the thread, so they are used where
[`await`](async.md) is: in `define-async`, `async-lambda`, a `go` block or a process.

```lisp
(define ch (chan))

(go (>! ch "hello"))

(define-async (reader)
  (<! ch))

(await (reader))
;=> "hello"
```

`(go body...)` starts the body as an async function and gives its task, which an `await` waits for.

## Buffers

| Form | What a put does when no taker is waiting |
|------|------------------------------------------|
| `(chan)` | waits for a take |
| `(chan n)` | goes in the buffer of `n`, and waits while it is full |
| `(chan n :drop)` | goes in the buffer, and is dropped if it is full |
| `(chan n :slide)` | goes in the buffer, and the oldest value is dropped if it is full |
| `(promise-chan)` | is the value, if it is the first. Every take gives it, for ever, and later puts are forgotten |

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

`(offer! ch value)` puts a value if that needs no waiting, and says whether it did. `(poll! ch)` takes one if there
is one, and gives it, or `nil`.

```lisp
(define ch (chan 1))
(list (offer! ch :a) (offer! ch :b) (poll! ch) (poll! ch))
;=> (true false :a nil)
```

## nil and closing

A channel never holds `nil`: putting it is an error, because `nil` is what a take gives once the channel is closed
and has nothing left. `(close! ch)` closes it. What it holds can still be taken, and a put to it gives `false`.

```lisp
(define ch (chan 2))
(offer! ch 1)
(close! ch)

(define-async (read-all)
  (list (<! ch) (<! ch) (>! ch 2)))

(await (read-all))
;=> (1 nil false)
```

`(close! ch error)` closes it with an exception, or a message, and the takers are given that error once the channel is
drained. `try` catches it as it does any error at an `await`:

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

`(doseq-chan (x ch) body...)` evaluates the body for each value until the channel is closed. `(to-chan coll)` makes
a channel of the items of a collection, and `(onto-chan! ch coll)` puts them on one, and closes it afterwards unless
`:keep-open` is given. `onto-chan!` gives a task, which is `true` once every item was accepted.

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

`(timeout ms)` is a channel that closes after `ms` milliseconds, so taking from it waits that long and gives `nil`.

```lisp
(define-async (wait-a-little)
  (<! (timeout 10))
  :done)

(await (wait-a-little))
;=> :done
```

## In processes

A process waits on a channel as it waits for a message, so it takes its turn and lets the others run. A channel is
immutable for the [sharing check](process-sharing.md), and may be given to `spawn`, captured, or sent.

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

A mailbox and a channel are both queues, and `forward` and `mailbox->chan` join them. `(forward ch pid)` starts a pump,
a process linked to the one that runs it, that takes each value of the channel and sends it to the pid. It gives the pid
of the pump. The pump ends, with the reason `:normal`, when the channel is closed, when the target ends, when the process
that started it ends for any reason, or when `(stop-forward pump)` is called, and it takes nothing more from the channel
once it has. With `:tell true` the values are told (see `tell`), so that a [server](servers.md) gets them in a `tell`
clause.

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

A channel that is closed with an error is told to the target, as `(:channel-error ch message)`, and the pump ends.
`:on-error :exit` has the pump end with the reason `(:channel-error message)` instead, and as it is linked to its owner,
that ends the owner too. `:on-close true` tells the target `(:channel-closed ch)` when the channel closes, with no error.

`(mailbox->chan tags size)` is for the other direction: it makes, in a process, a channel that gets the messages of the
process as they come in, so that `select` can wait for a channel and the mailbox together. A message has a tag if it is
that keyword, or a list that starts with it. `tags` is a keyword or a collection of them, or nothing to take every message.
The channel holds `size` messages, 16 unless said. A message that finds it full, or has none of the tags, stays in the
mailbox for `receive`. The channel is closed when the process ends.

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

Messages that are in the mailbox already, and have a tag, are put on the channel first, in order. The tags are data,
not a function, because they are looked at as the message is sent, by the sender.

### Asking with a channel

A channel can be sent in a message, as it is immutable for the sharing check, so a request can carry the channel that
its answer goes to. The one that asks waits for the answer on it, and needs no `call`, so it can wait for several
answers, or for one and a timeout, with `select`:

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

Processes that take from the same channel share its work, and each value goes to one of them. A supervisor that
starts them again when one crashes keeps the pool going; a job that was being worked on when its worker crashed is lost,
which is one reason to put jobs that matter on a channel that keeps them until they are done:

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

`select` waits for the first of several channel operations, and gives the result of its clause. A clause is
`(test binding body...)`. The test is `(<! ch)` (or just a channel) to take from it, or `(>! ch value)` to put to it. The
binding names what happened: the value taken (`nil` if the channel was closed and drained), or `true` for a put that was
accepted and `false` if the channel was closed. A binding written `(value channel)` names the channel as well. Exactly one
clause runs, and the operations of the others are withdrawn, so no value is taken or put by a clause that did not win.
It awaits, as `<!` does.

```lisp
(define results (chan))
(define errors (chan))

(go (<! (timeout 10)) (>! results 42))

(await (go (select ((<! results) v (list :result v))
                   ((<! errors) e (list :error e)))))
;=> (:result 42)
```

A timeout is a clause like any other, and `(:default body...)` runs at once if no operation is ready. With `:priority` as
the first argument the clauses are tried in order, rather than a ready one being chosen at random.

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

A put is a clause too, so a producer can give up on a slow consumer. Both ends of a rendezvous channel can be a `select`.

```lisp
(define pipe (chan))
(define cancel (chan))

(define producer (go (select ((>! pipe :hello) ok (if ok :sent :refused))
                             ((<! cancel) _ :cancelled))))
(define consumer (go (select ((<! pipe) (v ch) v))))
(list (await producer) (await consumer))
;=> (:sent :hello)
```

`(alts ops ...)` is what `select` is made of. It gives a task for the vector `#(value channel)`, where each of ops (a list or
vector) is a channel to take from, or a `#(channel value)` pair to put. With `:priority true` it prefers earlier operations, and with
`:default v` it gives `#(v :default)` at once if none is ready.

```lisp
(define c (chan 1))
(offer! c 7)
(await (alts (list c) :default :empty))
;=> #(7 #<chan fixed 1>)
```

## Looking inside

`(chan-info ch)` gives a map of the state of a channel: `:kind`, `:capacity`, `:count` (values buffered),
`:pending-puts`, `:pending-takes`, `:closed?`, `:error`, and the totals `:in`, `:out` and `:dropped`.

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
| `(chan)`, `(chan n)`, `(chan n :drop)`, `(chan n :slide)`, `(promise-chan)` | makes a channel |
| `(chan? x)` | true for a channel |
| `(chan-take ch)` | gives a task for the next value, or `nil` once closed and drained |
| `(chan-put ch value)` | gives a task for putting the value, which is `true` once accepted and `false` if closed |
| `(<! ch)`, `(>! ch value)` | `(await (chan-take ch))`, `(await (chan-put ch value))` |
| `(offer! ch value)`, `(poll! ch)` | put or take without waiting |
| `(close! ch)`, `(close! ch error)` | closes the channel |
| `(go body...)` | runs the body as an async function and gives its task |
| `(timeout ms)` | a channel that closes after `ms` milliseconds |
| `(to-chan coll)`, `(onto-chan! ch coll [:keep-open])`, `(doseq-chan (x ch) body...)` | collections and loops |
| `(select clause...)` | waits for the first of several channel operations, and runs its clause |
| `(alts ops :priority :default)` | the task behind `select`, giving `#(value channel)` |
| `(chan-info ch)` | the state of a channel as a map |
| `(forward ch pid :tell :on-error :on-close)` | starts a pump process that sends each value of the channel to the pid |
| `(stop-forward pump)` | stops a pump |
| `(mailbox->chan tags size)` | in a process, a channel of its incoming messages that have a tag |

`chan-take` and `chan-put` give the tasks themselves, for code that waits for several at once.

## Known limits

- Every `chan-take`, `chan-put`, `alts` or `select` a process starts (and so `<!` and `>!`) is withdrawn
  when that process ends, however it ends (exit, kill, a crash, a linked exit). It leaves no place in the queue of the
  channel, so it cannot swallow a later value, and the pending counts of `chan-info` fall back. If a take had already been
  given a value as the process ended, that value is lost with the process, as a message sent to it would be. A task made
  in a process is cancelled when the process ends, even if another process holds it, so share the channel and not the task. The .NET adapters keep to their own tokens.
- `mailbox->chan` looks at tags and not patterns.
