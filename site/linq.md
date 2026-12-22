# Using LINQ

You can call .NET's LINQ methods on lists, vectors, sets and lazy sequences. `System.Linq` is always in scope, so you
don't need to import it.

```lisp
(define numbers (list 3 1 2))

(.Sum numbers)
;=> 6
(.Max numbers)
;=> 3
(.Aggregate numbers 0 +)
;=> 6
(.Contains numbers 2)
;=> true
```

A LINQ method that returns an `IEnumerable<T>` returns a .NET object, which prints as `#<System.Object>` or similar.
The [sequence functions](sequences.md) read it like any other sequence.

```lisp
(define sorted (.OrderBy (list 3 1 2) identity))

(first sorted)
;=> 1
(map identity sorted)
;=> (1 2 3)
```

## What a method receives

A LINQ method gets a copy of the whole sequence as an array. It never returns for an endless sequence, so `take`
first.

```lisp
(.Sum (take 4 (range)))
;=> 6
```

The array's element type comes from the items. A list that mixes number types becomes an `object[]`, and a method such
as `.Sum` can't choose an overload for it. Use `reduce` instead.

```lisp
(.Sum (list 1 2.5))
;error> .Sum is ambiguous
```

```lisp
(reduce + (list 1 2.5))
;=> 3.5
```
