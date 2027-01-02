# Queues and semaphores

`lispish.stm` is a [built-in module](loading.md#built-in-modules) with a queue and a semaphore that wait inside
[transactions](transactions.md). New in 0.6.7.

```lisp
(require lispish.stm :as stm)

(def jobs (stm/queue))
(stm/put! jobs "wash")
(stm/put! jobs "dry")

(list (stm/take! jobs) (stm/take! jobs))
;=> ("wash" "dry")
```

Both are made of [trefs](transactions.md) and wait with [`retry`](transaction-waiting.md). Taking from a queue can
therefore be one change with others you make.

## Queues

`(stm/queue)` makes a queue that returns items in the order they were put. Only `put!` adds to it. `(stm/queue 10)` holds at most ten, and
`put!` waits while it's full.

`take!` waits while the queue is empty. To wait without blocking a thread, call it in
[`dosync-async`](transaction-waiting.md#which-dosync-to-use):

```lisp
(require lispish.stm :as stm)

(def jobs (stm/queue))
(def next-job (dosync-async (stm/take! jobs)))

(stm/put! jobs "wash")
(await next-job)
;=> "wash"
```

Put a `dosync` around several calls to make them one change. Here a job moves to another queue, and no one sees it in
neither:

```lisp
(require lispish.stm :as stm)

(def waiting (stm/queue))
(def running (stm/queue))
(stm/put! waiting "wash")

(dosync (stm/put! running (stm/take! waiting)))
(list (stm/size waiting) (stm/size running))
;=> (0 1)
```

[`or-else`](transaction-waiting.md#trying-something-else) takes from whichever queue has something:

```lisp
(require lispish.stm :as stm)

(def urgent (stm/queue))
(def normal (stm/queue))
(stm/put! normal "sweep")

(dosync (or-else (stm/take! urgent) (stm/take! normal)))
;=> "sweep"
```

## Typed queues

A queue from `(stm/queue)` takes any value. So [strict mode](strict-mode.md) doesn't know what `take!` returns.
`(stm/queue-of String)` makes a queue that only holds strings:

```lisp
(require lispish.stm :as stm)

(def names (stm/queue-of String))
(stm/put! names "Ada")

(defn next-name [(queue :type (stm/Queue String))] :returns String
  (stm/take! queue))

(next-name names)
;=> "Ada"
```

`(stm/Queue String)` is the type of that queue. Write it on a parameter or after `:returns`. `stm/Queue` alone is any
queue.

`put!` checks the value before it adds it. A value of another type throws, and the queue doesn't change:

```lisp
(require lispish.stm :as stm)

(def names (stm/queue-of String))
(stm/put! names (first [5]))
;error> put!: this queue holds String, but was given 5
```

A queue keeps the type it was made with. A `(stm/Queue Integer)` isn't a `(stm/Queue Number)`, and a queue from
`(stm/queue)` isn't a `(stm/Queue String)`. `(stm/queue-of String 10)` holds at most ten.

## Semaphores

A semaphore limits how much runs at once. `(stm/semaphore 2)` has two permits. `with-permit` waits for one, runs its
body, and gives the permit back, even if the body throws.

```lisp
(require lispish.stm :as stm)

(def permits (stm/semaphore 2))

(stm/with-permit permits
  (stm/available permits))
;=> 1
(stm/available permits)
;=> 2
```

`with-permit` uses `await`, so write it where [`await`](async.md) is allowed. `acquire!` and `release!` take and return a
permit yourself. Releasing more than you acquired throws an error.

## Queue or channel

Use a [channel](channels.md) to pass values from one part of a program to another. Use this queue when taking or
putting has to happen together with a change to a tref or another queue.
