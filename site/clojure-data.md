# Collections for Clojure developers

Vectors, maps and sets are written as in Clojure and never change. The library around them is smaller, and a few
familiar names behave differently.

## Same name, different behaviour

| In Lispish | What to know |
|---|---|
| `conj`, `disj` | Work on maps and sets only, not on lists, vectors or `nil` |
| `assoc` | Works on maps and `nil`, not on vectors |
| `get` | Doesn't work on a vector. Call the vector: `([10 20] 1)` |
| `nth` | Takes the index first: `(nth 1 xs)` |
| `set` | Takes the items: `(set 1 2)`. For a collection, `(apply set xs)` |
| `seq` | Is a [protocol](protocols.md), not a function. Use `empty?` |
| `format` | Uses .NET's `{0}`. [`cj-format`](format.md) takes `%d` and `%s` |
| `pr-str` | Takes one value |
| `=` | `(= 1 1.0)` is `true` |

```lisp
(conj [1 2] 3)
;error> conj: expected a map or set
```

To add to a vector, build a new one.

```lisp
(apply vector (concat [1 2] [3]))
;=> [1 2 3]
```

A string isn't a sequence. `count` works on it, but use `.ToCharArray` to go through its characters.

```lisp
(map identity (.ToCharArray "tea"))
;=> (\t \e \a)
```

A keyword looks itself up in a map, a .NET dictionary or `nil`. With anything else it throws an error, where Clojure
returns `nil`.

## Sequences

`map`, `filter`, `take` and `drop` are [lazy](lazy.md), and there's `lazy-seq`. Going through a map gives `[key value]`
vectors, which you read with `nth`.

```lisp
(map #(nth 0 %) {:a 1})
;=> (:a)
```

## What to write instead

| Clojure | Lispish |
|---|---|
| `(remove p xs)` | `(filter (complement p) xs)` |
| `(mapcat f xs)` | `(apply concat (map f xs))` |
| `(vec xs)` | `(apply vector xs)` |
| `(take-while p xs)` | `(.TakeWhile xs p)` |
| `(distinct xs)` | `(.Distinct xs)` |
| `(sort-by f xs)` | `(.OrderBy xs f)` |

There's also no `into`, `merge`, `update`, `get-in`, `assoc-in`, `partition`, `group-by`, `frequencies`, `zipmap`,
`repeat` or `iterate`.

Methods that start with a dot are [LINQ](linq.md), which works on any finite sequence. The result is a .NET sequence,
and the sequence functions read it.

```lisp
(map identity (.OrderBy ["ccc" "a" "bb"] count))
;=> ("a" "bb" "ccc")
```

## State and numbers

`atom`, `deref`, `@`, `reset!`, `swap!` and `compare-and-set!` work as in Clojure. There are no watches or validators,
and no refs or agents.

Numbers are .NET's, with ratios and `bigint`. A sum that's too big for a `long` becomes a `bigint`, so you don't need
`+'`.

```lisp
(+ 9223372036854775807 1)
;=> 9223372036854775808N
```

For changeable collections, use [`mutable-dict` and `mutable-set`](collections.md#mutable-dictionaries), which are
.NET's `Dictionary` and `HashSet`.
