# Waiting in a transaction

Sometimes a [transaction](transactions.md) can't go ahead yet. You want to take an item off a shelf, and the shelf is
empty. With `retry`, the transaction waits until something changes and then runs again.

```lisp
(def stock (tref 0))

(def sale
  (dosync-async
    (when (= @stock 0)
      (retry))
    (swap! stock dec)
    "sold"))

; The sale is waiting. This delivery wakes it.
(dosync (reset! stock 5))

(list (await sale) @stock)
;=> ("sold" 4)
```

`dosync-async` is the form of `dosync` that returns a task. It's here because the delivery comes later in the same
program. New in 0.6.7.

## Retry

`(retry)` gives up on this attempt and throws away what it changed. Lispish runs the block again after another
transaction changes one of the trefs that it read. You don't have to say which tref, or poll in a loop.

```lisp
(def checking (tref 100))

(defn withdraw [(account :type (TRef Integer)) (n :type Integer)]
  (dosync
    (when (< @account n)
      (retry))
    (swap! account - n)))

(withdraw checking 30)
;=> 70
```

Here there's enough money, so nothing waits. A call of `(withdraw checking 500)` would wait until a deposit brought the
balance up to 500.

Read a tref before you call `retry`. If the transaction has read none, nothing could ever wake it, so `retry` throws.

## Trying something else

`or-else` takes two or more branches and returns the value of the first one that doesn't call `retry`:

```lisp
(def checking (tref 20))
(def savings (tref 100))

(defn withdraw [(account :type (TRef Integer)) (n :type Integer)]
  (dosync
    (when (< @account n)
      (retry))
    (swap! account - n)))

(dosync
  (or-else (do (withdraw checking 50) "from checking")
           (do (withdraw savings 50) "from savings")
           "declined"))
;=> "from savings"
(list @checking @savings)
;=> (20 50)
```

A branch that retries leaves nothing behind. Its changes, its sends and its `after-commit` actions are dropped before the
next branch runs.

A last branch that never retries, like `"declined"`, means the transaction never waits. Leave it out and the transaction
waits for a change to anything that any branch read.

`(withdraw checking 50)` has a `dosync` of its own. Inside another transaction it joins that one, so the same function
works alone or as a branch.

## Which dosync to use

Both forms take `retry` and `or-else`. They differ in how they wait:

| Form | While it waits | Returns |
|---|---|---|
| `(dosync body...)` | blocks the thread | the value of the body |
| `(dosync-async body...)` | holds no thread | a task for that value |

Use `dosync` in ordinary functions and scripts. Use `(await (dosync-async ...))` when many
[processes](processes.md) or [async functions](async.md) may be waiting at once.

In the browser there's one thread, so a `dosync` that would have to wait throws. `dosync-async` works there.

## Giving up

To put a time limit on a wait, end `or-else` with `(after milliseconds body...)`, as you would
[`receive`](processes.md). It runs if the transaction is still waiting after that long:

```lisp
(def stock (tref 0))

(await
  (dosync-async
    (or-else (do (when (= @stock 0) (retry))
                 (swap! stock dec)
                 "sold")
             (after 100 "sold out"))))
;=> "sold out"
```

The limit counts from the first time the transaction has to wait. Changes that don't satisfy it don't start the limit
again. `(after 0 ...)` never waits, and `nil` milliseconds means no limit. New in 0.6.7.

To give up for another reason, have the transaction read a tref that says so:

```lisp
(def stock (tref 0))
(def closed (tref false))

(def sale
  (dosync-async
    (cond @closed "shop closed"
          (= @stock 0) (retry)
          :else (do (swap! stock dec) "sold"))))

(dosync (reset! closed true))

(await sale)
;=> "shop closed"
```

A `dosync-async` task keeps waiting after you stop awaiting it, and it can still commit. Ending a
[process](process-failure.md) ends its wait.

A runnable program that uses `retry`, `or-else` and `commute!` together is
[`examples/coffee-shop/shop.lsp`](https://github.com/bittercoder/lispish/blob/main/examples/coffee-shop/shop.lsp).
