# Transactions

Sometimes one change to your program's data is really several changes that belong together. Moving money takes it out
of one account and puts it into another, and you never want only half of that to happen.

If you've used a database, you've solved this before. You start a transaction, make your changes and commit. If
something goes wrong partway, the database rolls everything back.

Values in your program's memory have the same problem. Here two balances are kept in [atoms](atoms.md), which are
values that change one at a time. Something fails between the two changes, and 30 goes missing.

An atom is a container, so `checking` is the atom itself and `@checking` is the number inside it. The `@` is short for
`(deref checking)`, and reading a value this way is called *dereferencing*. Trefs are read the same way. The
[atoms page](atoms.md#atoms) has more.

```lisp
(def checking (atom 100))
(def savings (atom 0))

(try
  (swap! checking - 30)
  (throw (new System.Exception "something broke"))
  (swap! savings + 30)
  (catch System.Exception e (.Message e)))

(list @checking @savings)
;=> (70 0)
```

Other code running at the same time could also read the balances between the two changes. In a database, a
transaction protects you from both. Lispish gives you that for values in memory. It's new in 0.6.6.

## Transactions in memory

The technique is called *software transactional memory*, or STM. You mark which values take part, and you wrap the
changes that belong together in a block. Clojure has it built in, and there are libraries for F# and C#.

In Lispish, a value that takes part is a *tref* (a transactional reference), and the block is `dosync`:

```lisp
(def checking (tref 100))
(def savings (tref 0))

(try
  (dosync
    (swap! checking - 30)
    (throw (new System.Exception "something broke"))
    (swap! savings + 30))
  (catch System.Exception e (.Message e)))

(list @checking @savings)
;=> (100 0)
```

This time no money is lost. When an exception leaves `dosync`, none of its changes are kept. When the block finishes,
it *commits*, and all the changes appear to the rest of your program at once.

A transaction works much like one in a database, with one big difference. Trefs live in memory, so nothing is saved
when your program stops.

Use an atom for a value that changes on its own. Reach for trefs when two or more values have to agree with each other.

## Examples

### Many changes at once

[Agents](atoms.md#agents) run functions in the background. Here three of them move money at the same time, 1 at a
time, 300 times in all:

```lisp
(def checking (tref 1000))
(def savings (tref 0))

(defn transfer [(from :type (TRef Integer)) (to :type (TRef Integer)) (n :type Integer)]
  (dosync
    (swap! from - n)
    (swap! to + n)))

(def tellers (list (agent 0) (agent 0) (agent 0)))

(doseq [teller tellers]
  (dotimes [i 100]
    (send teller (fn [(count :type Integer)] (transfer checking savings 1) (inc count)))))

(doseq [teller tellers]
  (await teller))

(list @checking @savings)
;=> (700 300)
```

You didn't have to lock anything. Lispish runs each transaction and checks at the end whether another one got there
first. If one did, it runs your block again with the newer values.

To read several values that belong together, read them inside `dosync` too. `(dosync (list @checking @savings))`
returns both as they were at the same moment.

### A rule on one value

A *validator* is a function that approves each new value. Here the stock can't go below zero. When the validator says
no, the order isn't recorded either:

```lisp
(def stock (tref 1 :validator (fn [n] (>= n 0))))
(def orders (tref []))

(defn order [customer]
  (dosync
    (swap! orders conj customer)
    (swap! stock dec)))

(order "Ada")
(try
  (order "Grace")
  (catch System.Exception e "sold out"))
;=> "sold out"
(list @stock @orders)
;=> (0 ["Ada"])
```

### A rule across two values

At least one doctor has to stay on call. Each doctor may go home only if both are still there:

```lisp
(def alice-on-call (tref true))
(def bob-on-call (tref true))

(defn go-home [(me :type (TRef Boolean))] :returns Any
  (dosync
    (when (and @alice-on-call @bob-on-call)
      (reset! me false))))

(go-home alice-on-call)
(go-home bob-on-call)
(list @alice-on-call @bob-on-call)
;=> (false true)
```

This holds even if both leave at the same moment. A transaction runs again if a value it *read* has changed, so the
second doctor sees that the first has gone. Databases call this *serialisable* isolation.

## Inside dosync

Your block may run more than once, so anything you do in it may happen more than once. To do something only after the
changes are saved, use `after-commit`:

```lisp
(def stock (tref 3))

(dosync
  (swap! stock dec)
  (after-commit (println "sold one")))
;out> sold one
```

A `send` to an agent or a [process](processes.md) already waits for the commit, so you can use it as usual.

A transaction can also wait until the values are right, with [`retry`](transaction-waiting.md). For a total that many
transactions add to, [`commute!`](transaction-commute.md) stops them colliding.

Lispish throws an error if you try any of these inside `dosync`, because it couldn't undo or repeat them safely:

- changing an atom
- `await`, and calling an async function
- channel operations
- `dosync-async`
- starting, linking, monitoring, naming or ending a process

Some things are allowed but aren't undone: `set!`, changes to a .NET object and printing. A .NET thread that you start
inside `dosync` isn't part of the transaction.

## Reference

### Making and reading

| Function | What it does |
|---|---|
| `(tref value)` | makes a tref holding `value` |
| `(tref value :validator f)` | makes one that `f` has to approve |
| `(tref? x)` | returns `true` if `x` is a tref |
| `@ref` or `(deref ref)` | returns the value, inside `dosync` or outside it |

Store values that can't be changed in place, such as numbers, maps and vectors. A tref refuses a `mutable-dict` or a
`mutable-set`. Keep values that change separately in separate trefs, so their transactions don't collide.

### Running a transaction

`(dosync body...)` runs the body as one transaction and returns its last value. A `dosync` inside another joins it, so
both commit together. A `def` inside the body isn't visible outside it, as with `let`.

Start the body with `:isolation :snapshot` for [snapshot isolation](transaction-snapshot.md), which checks only what the
transaction changes.

A transaction that has to start over 10,000 times gives up and throws.

[`retry`, `or-else` and `dosync-async`](transaction-waiting.md) are for a transaction that has to wait.

`(after-commit body...)` runs the body once the transaction commits. It returns `nil`, and throws outside `dosync`.

### Changing a value

| Function | Use it to | Returns |
|---|---|---|
| `(swap! ref f & args)` | work out the new value with `(f old args...)` | the new value |
| `(reset! ref value)` | replace the value, whatever it was | `value` |
| `(compare-and-set! ref expected value)` | replace it only if it's `expected` | `true` or `false` |

`ref` is a tref or an atom. All three change a tref only inside `dosync`, and an atom only outside it. Anywhere else,
they throw.

Inside `dosync`, you see your own changes right away. Everyone else sees them after the commit.

### Validators and watches

| Function | What it does |
|---|---|
| `(set-validator! ref f)` | sets the validator, or removes it with `nil` |
| `(get-validator ref)` | returns the validator, or `nil` |
| `(add-watch ref key f)` | calls `(f key ref old new)` after each commit that writes to the tref |
| `(remove-watch ref key)` | removes that watch |

A validator is asked before the commit. If it returns `false`, the transaction throws and nothing changes.
