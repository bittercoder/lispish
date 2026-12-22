# .NET and concurrency

## Calling .NET

Where Clojure writes `(Math/max 3 7)` and `(.toUpperCase s)`, Lispish writes a **colon** for a static member, because `/`
is for module aliases, and a dot for an instance member.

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
(try (f) (catch Exception e (g e)) (finally (h)))
---
(try (f) (catch System.Exception e (g e)) (finally (h)))
```

A dot works in place of the colon, so `(System.Math.Max 3 7)` is the same call, but it is less precise: see
[Calling .NET](dotnet.md#members).

A new object is `(new Type args...)`. See [Calling .NET](dotnet.md) and [Types and conversions](dotnet-types.md).

## Exceptions

`try`, `catch` and `finally` take .NET exception types, and `throw` takes an exception object. There is no `ex-info`.
Your own exception types can be defined. See [Throwing and catching](errors.md) and [Your own exceptions](exceptions.md).

## Concurrency

Clojure's `future`, `agent` and `core.async` are not there. Lispish has Erlang-style processes, each with a mailbox, with
servers and supervisors built on them, and `await` for .NET tasks. See [Processes](processes.md) and [Async](async.md).

## Classes and interfaces

`defclass`, `definterface` and `reify` make real .NET classes and interfaces, which Clojure would reach with `gen-class`
or `proxy`. See [Classes](classes.md) and [Interfaces and reify](interfaces.md).
