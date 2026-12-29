# .NET and concurrency for Clojure developers

Lispish runs on .NET, where Clojure runs on Java. Calling methods looks familiar, but static members, types and `go`
blocks are different.

## Calling .NET

An instance member starts with a dot, as in Clojure. A static member is written with a **colon**, because `/` is for
module aliases.

```compare clojure
(.toUpperCase "tea")
---
(.ToUpper "tea")
;=> "TEA"
===
(Math/max 3 7)
---
(System.Math:Max 3 7)
;=> 7
===
Math/PI
---
System.Math:PI
;=> 3.141592653589793
```

`new` makes an object. There's no `(Type. args)`, and no `..`: chain calls with `->` or `doto`.

```compare clojure
(import 'java.util.ArrayList)
(ArrayList.)
---
(import System.Collections.Generic.List<>)
(new List<int>)
```

See [Calling .NET](dotnet.md) and [Types and conversions](dotnet-types.md).

### Classes and interfaces

`definterface` and `reify` are [there](interfaces.md). [`defclass`](classes.md) makes a .NET class, where you'd use
`deftype` or `gen-class`.

## Exceptions

`try`, `catch` and `finally` take .NET exception types. `using` closes a resource, as `with-open` does.

There's no `ex-info`. `throw` takes an exception object, and [`defexception`](exceptions.md) makes a type of your own
with named fields.

```lisp
(defexception OutOfStock [Item])

(try (throw (new OutOfStock "Sold out" "tea"))
  (catch OutOfStock e
    (.Item e)))
;=> "tea"
```

## State

[Atoms and agents](atoms.md) work as in Clojure, with watches and validators. Software transactional memory is here
too. A ref is called a [tref](transactions.md), and you change it with `swap!` and `reset!`.

```compare clojure
(def account (ref 100))
(dosync (alter account - 30))
---
(def account (tref 100))
(dosync (swap! account - 30))
;=> 70
===
(def account (ref 100))
(dosync (ref-set account 0))
---
(def account (tref 100))
(dosync (reset! account 0))
;=> 0
```

These behave differently:

- Transactions are *serialisable*. A transaction runs again if a ref it only read has changed, so there's no `ensure`.
- [`commute!`](transaction-commute.md) returns `nil`, and a tref that the transaction reads is still checked.
- There's no `io!`. Use [`after-commit`](transactions.md#inside-dosync) for work that must happen once.
- Changing an atom inside `dosync` throws.
- [`retry` and `or-else`](transaction-waiting.md) let a transaction wait for a ref to change. Clojure has neither.
- `ref?` is for the ref that `monitor` returns. Use `tref?`.

## Channels and go

[Channels](channels.md) work much like core.async, with `chan`, `>!`, `<!`, `>!!`, `<!!`, `alts` and `close!`.

One difference matters. A `go` block returns a .NET task, not a channel, so you read its result with
[`await`](async.md).

```compare clojure
(<!! (go (+ 1 2)))
---
(await (go (+ 1 2)))
;=> 3
```

## Processes

There's no `future` or `promise`. [Agents](atoms.md#agents) are there. For work that waits for messages, use
Erlang-style [processes](processes.md). Each has a mailbox, and [supervisors](supervisors.md) restart them when they fail.

```lisp
(def pinger
  (spawn (fn-async []
           (receive :ping (println "pong")))))

(send pinger :ping)
(await (wait-exit pinger))
;out> pong
;=> :normal
```
