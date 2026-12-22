# Choosing between channels

`select` waits for the first of several [channel](channels.md) operations to be ready. It runs that operation's clause
and returns the result.

```lisp
(define results (chan))
(define errors (chan))

(go (<! (timeout 10)) (>! results 42))

(await (go (select ((<! results) v (list :result v))
                   ((<! errors) e (list :error e)))))
;=> (:result 42)
```

Like `<!`, `select` only works inside `define-async`, `async-lambda` or a `go` block.

## Clauses

A clause is `(test binding body...)`. The test is one of these:

- `(<! ch)`, or only the channel, to take a value
- `(>! ch value)` to put a value

For a take, the binding is the value taken, or `nil` if the channel is closed and empty. For a put, it's `true` if the
value was accepted and `false` if the channel was closed. Write `(value channel)` as the binding to get the channel too.

Exactly one clause runs. The other operations are withdrawn, so their values are neither taken nor put.

If several operations are ready, `select` chooses one at random. Pass `:priority` as the first argument to try the
clauses in order.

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

## Timeouts and defaults

`(timeout ms)` creates a channel that closes after `ms` milliseconds. A take from it waits that long and returns `nil`.

```lisp
(define-async (wait-a-little)
  (<! (timeout 10))
  :done)

(await (wait-a-little))
;=> :done
```

In a `select`, a timeout is an ordinary clause. A `(:default body...)` clause runs at once if no operation is ready. A
`select` can have only one.

```lisp
(define quiet (chan))

(list (await (go (select ((<! quiet) v v)
                         ((timeout 20) _ :timed-out))))
      (await (go (select ((<! quiet) v v)
                         (:default :nothing-yet)))))
;=> (:timed-out :nothing-yet)
```

## Putting in a select

A clause can put a value, so a producer can give up on a slow consumer. Both sides of an unbuffered channel can use
`select`.

```lisp
(define pipe (chan))
(define cancel (chan))

(define producer (go (select ((>! pipe :hello) ok (if ok :sent :refused))
                             ((<! cancel) _ :cancelled))))
(define consumer (go (select ((<! pipe) (v ch) v))))
(list (await producer) (await consumer))
;=> (:sent :hello)
```

## alts

`select` is built on `alts`. Use `alts` when the list of operations is only known at run time.

`(alts ops)` returns a task whose result is the vector `#(value channel)`. `ops` is a list or vector. Each item is a
channel to take from, or a `#(channel value)` pair to put.

With `:priority true`, earlier items are preferred. With `:default v`, the result is `#(v :default)` if nothing is ready.

```lisp
(define c (chan 1))
(offer! c 7)
(await (alts (list c) :default :empty))
;=> #(7 #<chan fixed 1>)
```
