# Channels

One part of a program often makes work that another part handles, such as orders to be packed. The two run at different
speeds, and it may not matter which of several workers takes each order.

A *channel* passes values between them, like a channel in Clojure's core.async. One side puts values on the channel and
the other takes them off. The two sides can be .NET tasks or [processes](processes.md).

`(chan)` creates a channel. `(>! ch value)` puts a value on it and `(<! ch)` takes one. A channel made this way has no
buffer, so a put waits until something takes the value.

```lisp
(def ch (chan))

(go (>! ch "hello"))

(<! ch)
;=> "hello"
```

`(go body...)` runs the body as an async function and returns its task. The script carries on while the put waits.

`>!` and `<!` wait without blocking the thread. You can use them wherever you can use [`await`](async.md): at the top
level, and in `defn-async`, `fn-async` or a `go` block. Inside a `fn` they're an error.

Several tasks and [processes](processes.md) can share one channel. A channel is a value, so you can pass it to a
function or capture it. [Channels and mailboxes](actors.md#compared-with-what-you-know) says when to use which.

## Buffers

A buffer lets a put finish before anything takes the value.

| Form | When no take is waiting, a put |
|------|--------------------------------|
| `(chan)` or `(chan 0)` | waits for one |
| `(chan n)` | adds to a buffer of `n` values, and waits if it's full |
| `(chan n :drop)` | adds to the buffer, and drops the new value if it's full |
| `(chan n :slide)` | adds to the buffer, and drops the oldest value if it's full |

A put to a full `:drop` or `:slide` channel still succeeds.

The next example fills two full-size buffers without waiting. `offer!` puts a value only if that needs no wait, and
`poll!` takes one only if one is there. `doseq` runs both puts for each of 1, 2 and 3.

```lisp
(def dropping (chan 2 :drop))
(def sliding (chan 2 :slide))

(doseq [x '(1 2 3)]
  (offer! dropping x)
  (offer! sliding x))

(list (poll! dropping) (poll! dropping) (poll! sliding) (poll! sliding))
;=> (1 2 2 3)
```

`(promise-chan)` holds one value: the first one put on it. Every take returns that value. Later puts are ignored, although they still return `true`.

```lisp
(def answer (promise-chan))
(list (offer! answer 1) (offer! answer 2) (poll! answer) (poll! answer))
;=> (true true 1 1)
```

## Waiting and not waiting

### Blocking a thread

`(>!! ch value)` and `(<!! ch)` also put and take, but they block the thread while they wait, so they work in any function.

```lisp
(def ch (chan 1))

(defn round-trip [(value :type String)] :returns Any
  (>!! ch value)
  (<!! ch))

(round-trip "hello")
;=> "hello"
```

Prefer `<!` and `>!` in a `go` block, an async function or a [process](processes.md). Each `<!!` or `>!!` that's waiting
holds a thread of its own. In the browser they throw if they'd have to wait.

### Without waiting

`(offer! ch value)` puts a value only if it can do so without waiting. It returns `true` if the put succeeded.

`(poll! ch)` takes a value only if one is ready. It returns the value, or `nil`.

```lisp
(def ch (chan 1))
(list (offer! ch :a) (offer! ch :b) (poll! ch) (poll! ch))
;=> (true false :a nil)
```

## Closing

`(close! ch)` closes a channel. You can still take the values it holds, but a put returns `false`.

A take returns `nil` when the channel is closed and empty. For that reason a channel never holds `nil`, and putting `nil`
on one is an error.

```lisp
(def ch (chan 2))
(offer! ch 1)
(close! ch)

(list (<! ch) (<! ch) (>! ch 2))
;=> (1 nil false)
```

You can also close a channel with an error: `(close! ch error)`, where `error` is an exception or a message. Once the
remaining values have been taken, each take throws that error. Catch it with `try`, as you would any error from an
`await`. A message arrives as a `System.InvalidOperationException`.

```lisp
(def ch (chan 2))
(offer! ch 1)
(close! ch (new System.InvalidOperationException "gave up"))

(list (<! ch)
      (try (<! ch) (catch System.InvalidOperationException e (.Message e))))
;=> (1 "gave up")
```

## Loops and collections

`(doseq-chan [x ch] body...)` evaluates the body for each value until the channel is closed.

`(to-chan coll)` creates a channel holding the items of a collection.

The example adds the values into an [atom](atoms.md), which holds a value that `swap!` changes and `deref` reads.

```lisp
(defn-async total [ch]
  (let [sum (atom 0)]
    (doseq-chan [x ch]
      (swap! sum (fn [n] (+ n (expect Integer x)))))
    (deref sum)))

(await (total (to-chan '(1 2 3 4))))
;=> 10
```

`(onto-chan! ch coll)` puts the items of a collection on a channel you already have, then closes it. Pass `:keep-open`
to leave it open. It returns a task. The task's result is `true` if every item was accepted, and `false` if the channel
was closed first.

If the collection throws part way, or holds a `nil`, the channel is [closed with that
error](#closing). Takers get the values before it, and then the error. With `:keep-open`, only the task gets the error.

`(ch/into [] ch)` collects the values of a channel into a vector. In this example the fourth value throws, because `+`
can't add a string to a number, and `ch/into` throws that error.

```lisp
(defn label [(n :type Integer)] (if (= n 3) (+ n "three") n))

(await (ch/into [] (to-chan (map label (range 6)))))
;error> +:
```

```lisp
(def ch (chan 3))
(close! ch)
(await (onto-chan! ch '(1 2 3)))
;=> false
```

## Looking inside

`(chan-info ch)` returns a map describing a channel. Its keys are `:kind`, `:capacity`, `:count` (the number of
buffered values), `:pending-puts`, `:pending-takes`, `:closed?`, `:error`, and the totals `:in`, `:out` and `:dropped`. `:dropped`
counts the values a dropping or sliding buffer threw away, and the items a [`split`](channel-stages.md) had for a closed
port.

```lisp
(def ch (chan 2 :slide))
(doseq [x '(1 2 3)] (offer! ch x))
(let [info (chan-info ch)]
  (list (get info :kind) (get info :count) (get info :in) (get info :dropped)))
;=> (:sliding 2 3 1)
```

`>!` and `<!` await the tasks that `chan-put` and `chan-take` return. Call those two yourself when you need the tasks,
for example to wait for several at once. The [reference](reference/channels.md) lists every channel function.

### Limits

A channel can have at most 1,024 puts and 1,024 takes waiting. One more throws an error. Reaching the limit usually
means that nothing is taking from the channel, or nothing is putting to it.

To wait on several channels at once, see [Choosing between channels](channel-select.md). To move values between a
channel and a mailbox, see [Connecting channels and mailboxes](channel-mailboxes.md).
