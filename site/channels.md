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
immutable for the [sharing check](processes.md), and may be given to `spawn`, captured, or sent.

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

`chan-take` and `chan-put` give the tasks themselves, for code that waits for several at once.
