# Data, in Clojure's terms

Vectors, maps and sets have literals, and as in Clojure they never change. Their items are evaluated. A vector is
written with `#(` and a list with `(list 1 2 3)` or a quote.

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
'(1 2)
---
'(1 2)
```

## Collection functions

`assoc`, `dissoc`, `conj` and `disj` work on maps and sets. `conj` and `assoc` don't work on a vector.

`nth` takes the index first, and `get` doesn't work on a vector.

```lisp
(nth 1 #("a" "b" "c"))
;=> "b"
(count (assoc {:a 1} :b 2))
;=> 2
```

There's no `update`, `get-in`, `assoc-in`, `merge` or `into`. See [Collections](collections.md).

## State

An atom works as it does in Clojure, with `atom`, `deref`, `reset!`, `swap!` and `compare-and-set!`.

```lisp
(define counter (atom 0))
(swap! counter + 5)
;=> 5
(deref counter)
;=> 5
```

For state that needs more than that, use a [process](processes.md).

## Changeable collections

`mutable-dict` and `mutable-set` make .NET's `Dictionary` and `HashSet`, which are changed in place. `immutable?`
returns `true` if a value is safe to share. See [Mutable dictionaries](collections.md#mutable-dictionaries).

## Numbers

Numbers are .NET's, including `int`, `long`, `double` and `decimal`. Write `1.15M` for a decimal. There are ratios, as
in Clojure.

A sum that overflows a `long` becomes a `bigint` and doesn't wrap, so there's no `+'` to remember. See
[Numbers](numbers.md).

```lisp
(+ 9223372036854775807 1)
;=> 9223372036854775808N
```

## Sequences

`map`, `filter`, `take` and `drop` are lazy, as in Clojure. They work on any sequence, including a .NET `IEnumerable`
and `nil`. You can write your own lazy sequences with `lazy-seq`. See [Sequences](sequences.md) and
[Lazy sequences](lazy.md).

`seq` is a [protocol](protocols.md), not a function. Use `empty?` to test for an empty sequence.
