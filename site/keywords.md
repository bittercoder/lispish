# Keywords and symbols

A keyword, such as `:name`, is a constant that evaluates to itself. A symbol is a name, and evaluating it looks up the
value it's bound to. Both are case-sensitive.

[Quoting](quoting.md) with `'` returns an expression as it's written, without evaluating it. That is how you get a
symbol as a value.

```lisp
(def answer 42)

answer
;=> 42
'answer
;=> answer
:answer
;=> :answer
'(+ 1 answer)
;=> (+ 1 answer)
```

Keywords are the usual keys of a [map](collections.md).

## Looking things up

A keyword is also a function. Call it with a map to get the value for that key. It returns `nil`, or the default you
give it, when the map has no such key.

```lisp
(def book {:title "Emma"})

(:title book)
;=> "Emma"
(:year book)
;=> nil
(:year book 1815)
;=> 1815
(map :title (list book {:title "Persuasion"}))
;=> ("Emma" "Persuasion")
```

A map, set or vector is a function too. A map takes a key and an optional default. A set returns the item if it holds
it, and `nil` if it doesn't. A vector takes an index, counting from 0.

```lisp
({"tea" 2} "tea")
;=> 2
(filter (fn [n] (has? #{1 3} n)) (list 1 2 3))
;=> (1 3)
(map ["low" "high"] (list 1 0))
;=> ("high" "low")
```

An index outside the vector throws an error. `nth` returns `nil` instead.

```lisp
([10 20] 2)
;error> Index 2 is out of range for a vector of 2 items
```

A test must give `true` or `false`, so ask a set with `has?` there, as above.

You can pass any of these where a function is taken, including to a .NET method that takes a delegate. A .NET method
that can also take the value itself is given the value.

`sort` needs a function that compares two items, so it throws an error for these. A
[mutable dictionary or set](collections.md#mutable-collections) isn't a function. Read it with `get` or `has?`.
