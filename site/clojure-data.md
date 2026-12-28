# Collections for Clojure developers

Vectors, maps and sets are written as in Clojure and never change. The library around them is smaller, and a few
familiar names behave differently.

## Same name, different behaviour

| In Lispish | What to know |
|---|---|
| `seq` | Is a [protocol](protocols.md), not a function. Use `empty?` |
| `format` | Uses .NET's `{0}`. [`cj-format`](format.md) takes `%d` and `%s` |
| `=` | `(= 1 1.0)` is `true` |

A string isn't a sequence. `count` works on it, but use `.ToCharArray` to go through its characters.

```lisp
(map identity (.ToCharArray "tea"))
;=> (\t \e \a)
```

A keyword looks itself up in a map, a .NET dictionary or `nil`. With anything else it throws an error, where Clojure
returns `nil`.

## Sequences

`map`, `filter`, `take` and `drop` are [lazy](lazy.md), and there's `lazy-seq`. Going through a map gives `[key value]`
vectors, which you can [destructure](destructuring.md).

```lisp
(for [[k v] {:a 1}] k)
;=> (:a)
```

## What's missing

There's no `into`, `merge`, `update`, `get-in`, `assoc-in`, `partition`, `group-by`, `frequencies`, `zipmap`, `repeat`
or `iterate`.

Methods that start with a dot are [LINQ](linq.md), which works on any finite sequence. The result is a .NET sequence,
and the sequence functions read it.

```lisp
(map identity (.OrderByDescending ["ccc" "a" "bb"] count))
;=> ("ccc" "bb" "a")
```

## State and numbers

[Atoms and agents](atoms.md) work as in Clojure, with watches and validators. A ref is called a [tref](transactions.md), and `swap!` and `reset!`
change it inside `dosync` in place of `alter` and `ref-set`. Transactions are serialisable, so there's no `ensure`.
There's no `commute` or `io!`, and changing an atom inside `dosync` throws.

Numbers are .NET's, with ratios and `bigint`. A sum that's too big for a `long` becomes a `bigint`, so you don't need
`+'`.

```lisp
(+ 9223372036854775807 1)
;=> 9223372036854775808N
```

For changeable collections, use [`mutable-dict` and `mutable-set`](collections.md#mutable-dictionaries), which are
.NET's `Dictionary` and `HashSet`.
