# Data, in Clojure's terms

## Literals

Vectors, maps and sets have literals: `#(1 2 3)`, `{:a 1}` and `#{1 2}`. As in Clojure they never change and their items are
evaluated, but a vector is written with `#(` and not `[`. A list is a different thing, written `(list 1 2 3)` or quoted.

```compare clojure
[1 2 3]
---
#(1 2 3)
===
{:a 1}
---
{:a 1}
===
#{1 2}
---
#{1 2}
===
(atom 0)
---
(atom 0)
```

The items are evaluated, so `{:total (+ 1 2)}` is `{:total 3}`.

## State

An atom works as it does in Clojure: `atom`, `deref`, `reset!`, `swap!` and `compare-and-set!`. For state with more
going on than that, Lispish has processes, covered under [.NET and concurrency](clojure-dotnet.md).

```lisp
(define counter (atom 0))
(swap! counter + 5)
;=> 5
```

## Changeable collections

Clojure's own collections are all immutable. Lispish adds the changeable .NET ones, `mutable-dict` and `mutable-set`,
for when a dictionary is wanted that is changed in place. `immutable?` says whether a value is safe to share. See
[Collections](collections.md).

## Numbers

Numbers are .NET's: `int`, `long`, `double` and `decimal`, with `1.15M` for a decimal. There are ratios, as in Clojure. A
sum that overflows a `long` becomes a `bigint` and does not wrap, so there is no `+'` to remember. See [Numbers](numbers.md).

```lisp
(+ 9223372036854775807 1)
;=> 9223372036854775808N
```

## Sequences

`map`, `filter`, `take` and `drop` are lazy, as in Clojure, and work on any sequence, which includes a .NET `IEnumerable`
and `nil`. A sequence can also be made lazy by hand with `lazy-seq`. See [Sequences](sequences.md) and
[Lazy sequences](lazy.md).
