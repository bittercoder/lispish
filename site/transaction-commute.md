# Changes that don't collide

Some changes come out the same in any order, such as adding to a total. With `commute!`, a
[transaction](transactions.md) makes a change like that without running again when another one gets there first.

```lisp
(def tea (tref 50))
(def coffee (tref 50))
(def sold (tref 0))

(defn sell [(shelf :type (TRef Integer)) (n :type Integer)]
  (dosync
    (swap! shelf - n)
    (commute! sold + n)))

(sell tea 3)
(sell coffee 2)
(list @tea @coffee @sold)
;=> (47 48 5)
```

A sale of tea and a sale of coffee have nothing in common except `sold`. With `swap!`, two that overlap collide on it, and
one of them runs its whole body again. With `commute!` they don't. New in 0.6.7.

## How it works

`(commute! ref f & args)` doesn't read the tref. It remembers `f`, and calls `(f value args...)` when the transaction
commits, with the value the tref holds by then. Other commits to it in the meantime are fine.

Use it for `+`, `conj`, `max` and other changes where the order doesn't matter. Use `swap!` where it does, or where what
you do next depends on the value.

`commute!` returns `nil`, because the new value isn't known until the commit. A number that each caller must get for
itself, such as an order number, needs `swap!`:

```lisp
(def next-order (tref 1000))

(dosync (swap! next-order inc))
;=> 1001
```

## When it acts like swap!

If the same transaction reads the tref with `@`, before or after the `commute!`, the tref is checked like any other. The
transaction runs again if someone else changes it.

```lisp
(def seats-sold (tref 0))

(dosync
  (commute! seats-sold inc)
  @seats-sold)
;=> 1
```

The same applies to a tref that the transaction has already changed with `swap!` or `reset!`.

## What the function can do

Lispish may call `f` more than once, so it should only return the new value. It can't read or change a tref. Pass what
it needs as arguments:

```lisp
(def log (tref []))
(def user (tref "Ada"))

(dosync
  (commute! log conj @user))
;=> nil
@log
;=> ["Ada"]
```

A [validator](transactions.md#validators-and-watches) is asked about the value that's committed, and watches are told
of it.

## Finding the trefs that collide

`(tref-conflicts ref)` returns how many times work had to be done again because another commit changed the tref. It
counts a transaction that runs again, and a `commute!` function that's called again. A [`retry`](transaction-waiting.md)
isn't counted. New in 0.6.7.

```lisp
(def total (tref 0))

(dosync (swap! total inc))
(tref-conflicts total)
;=> 0
```

Read it before and after your program does some work. A tref whose count grows quickly is one that many transactions
change. If the order of those changes doesn't matter, use `commute!`. Otherwise, try splitting the value into several
trefs.
