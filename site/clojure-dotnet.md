# .NET and concurrency

Lispish runs on .NET, so calls, exceptions and concurrency use .NET types where Clojure uses Java's.

## Calling .NET

A static member is written with a **colon**, because `/` is for module aliases. An instance member starts with a dot, as
in Clojure.

```compare clojure
(Math/max 3 7)
---
(System.Math:Max 3 7)
===
(.toUpperCase s)
---
(.ToUpper s)
===
(StringBuilder.)
---
(new System.Text.StringBuilder)
===
(import 'java.util.ArrayList)
---
(import System.Text.StringBuilder :as Builder)
```

See [Calling .NET](dotnet.md) and [Types and conversions](dotnet-types.md).

## Exceptions

`try`, `catch` and `finally` take .NET exception types. `throw` takes an exception object, and there's no `ex-info`. You
can [define your own exceptions](exceptions.md). See [Throwing and catching](errors.md).

```compare clojure
(try (f)
  (catch Exception e (g e))
  (finally (h)))
---
(try (f)
  (catch System.Exception e (g e))
  (finally (h)))
```

## Channels

[Channels](channels.md) work much like core.async, with `chan`, `go`, `>!`, `<!`, `alts` and `close!`. A `go` block
returns a .NET task. `>!!` and `<!!` [block the thread](channels.md#blocking-a-thread), as in Clojure.

```compare clojure
(def ch (chan 1))
(>!! ch 1)
(<!! ch)
---
(define ch (chan 1))
(>!! ch 1)
(<!! ch)
```

## Processes and tasks

There's no `future` or `agent`. For work and state that run on their own, use Erlang-style
[processes](processes.md), each with a mailbox. Servers and [supervisors](supervisors.md) are built on them.

To wait for a .NET task, use [`await`](async.md).

## Classes and interfaces

`definterface` and `reify` are there. `defclass` makes a .NET class, where you'd use `gen-class` or `deftype`. See
[Classes](classes.md) and [Interfaces and reify](interfaces.md).
