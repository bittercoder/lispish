# Transactions

A *tref* holds a value that you change inside `dosync`, so that several values change together or not at all. It's
Clojure's `ref`, and Lispish has had it since {{next}}.

```lisp
(def checking (tref 100))
(def savings (tref 0))

(defn transfer [from to n]
  (dosync
    (swap! from - n)
    (swap! to + n)))

(transfer checking savings 30)
(list @checking @savings)
;=> (70 30)
```

`@checking` reads the value, inside `dosync` or outside it.

## Changing a value

Three functions change a tref. The same three change an [atom](atoms.md), which is for a value that changes on its own.
A tref can only be changed inside `dosync`, and an atom only outside it.

| Function | Signature | Use it to | Returns |
|---|---|---|---|
| `swap!` | `(swap! ref f & args)` | work out the new value from the old one | the new value |
| `reset!` | `(reset! ref value)` | replace the value, whatever it was | `value` |
| `compare-and-set!` | `(compare-and-set! ref expected value)` | replace the value only if it's `expected` | `true` or `false` |

`ref` is a tref or an atom. `swap!` calls `(f old args...)`, so `(swap! total + 5)` adds 5 to `total`.

| Function | Tref inside `dosync` | Tref outside | Atom inside `dosync` | Atom outside |
|---|---|---|---|---|
| `swap!` | changes it at commit | throws | throws | changes it at once |
| `reset!` | changes it at commit | throws | throws | changes it at once |
| `compare-and-set!` | compares and changes in the transaction | throws | throws | compares and changes at once |

Inside `dosync`, your next read sees the new value. Other code sees it after the commit. `swap!` on an atom calls `f` again if another
process changes the atom meanwhile. With a tref, the whole body runs again.

```lisp
(def total (tref 10))

(dosync (swap! total + 5))
;=> 15
(dosync (reset! total 100))
;=> 100
(dosync (compare-and-set! total 100 0))
;=> true
(dosync (compare-and-set! total 100 1))
;=> false
@total
;=> 0
```

## Conflicts

A transaction sees every tref as it was at one moment. Its own changes are visible to it, and to nothing else until it
*commits*. If another transaction committed a change to a tref that this one read or wrote, the body runs again.

This is called *serialisable* isolation: the result is as if the transactions had run one at a time. Two transactions
that each check what the other changes can't both succeed on old values.

```lisp
(def alice-on-call (tref true))
(def bob-on-call (tref true))

(defn go-home [me]
  (dosync
    (when (and @alice-on-call @bob-on-call)
      (reset! me false))))

(go-home alice-on-call)
(go-home bob-on-call)
(list @alice-on-call @bob-on-call)
;=> (false true)
```

The body of `dosync` has a scope of its own, as `let`'s does, so a `def` inside it isn't seen outside.

A `dosync` inside another joins it, and both commit together. An exception that leaves the outer `dosync` drops every
change. A transaction that's overtaken 10,000 times throws.

## Effects

The body may run more than once, so keep effects out of it. A `send` to an [agent](atoms.md) or a
[process](processes.md) waits until the commit. `after-commit` does the same for any other code.

```lisp
(def stock (tref 3))

(dosync
  (swap! stock dec)
  (after-commit (println "sold one")))
;out> sold one
```

These throw inside `dosync`:

- changing an atom
- `await`, and calling an async function
- channel operations
- starting, linking, monitoring, naming or ending a process

```lisp
(def total (tref 0))
(def attempts (atom 0))

(dosync
  (swap! attempts inc)
  (swap! total inc))
;error> not allowed inside dosync
```

Nothing undoes `set!`, a change to a .NET object, or a line already printed. A lazy sequence that reads a tref reads it
when the sequence is produced, which may be after the transaction.

## What to put in a tref

Use immutable values, such as numbers, maps and vectors. A retry can't undo a change made inside the value, and a tref
refuses a `mutable-dict` or a `mutable-set`.

A tref takes a [validator and watches](atoms.md#watches-and-validators), like an atom. The validator is asked before the
commit, and if it returns `false` nothing changes. Watches are called after it, once for each tref that was changed.

```lisp
(def a (tref 10 :validator (fn [n] (>= n 0))))
(def b (tref 0))

(dosync
  (swap! b + 20)
  (swap! a - 20))
;error> the validator refused -10
```

Put values that change separately in separate trefs. Two transactions that change different keys of one map in one tref
still conflict.
