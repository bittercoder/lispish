# Using LINQ

You can call .NET's LINQ methods on lists, vectors, sets and lazy sequences. `System.Linq` is always in scope, so you
don't need to import it.

```lisp
(def numbers (list 3 1 2))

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
(def (sorted :type (Seq Integer)) (.OrderBy (list 3 1 2) identity))

(first sorted)
;=> 1
(map identity sorted)
;=> (1 2 3)
```

## Passing a function

Pass a function where a LINQ method takes a delegate.

```lisp
(def words (list "fig" "apple" "kiwi"))

(.Sum words (fn [w] (count w)))
;=> 12
(.Max words (fn [w] (count w)))
;=> 5
(.First words (fn [w] (> (count w) 3)))
;=> "apple"
```

`.Sum`, `.Average`, `.Min` and `.Max` have a .NET overload for each type the function could return. Lispish calls your
function once for each item, then picks the overload that suits the results. New in 0.6.7.

| The function returns | The method works in |
|---|---|
| whole numbers | `long` |
| doubles, or doubles and whole numbers | `double` |
| decimals, or decimals and whole numbers | `decimal` |

`nil` results are passed over. Returning both doubles and decimals is an error. `.Min` and `.Max` also take strings,
dates and other values that can be compared, as long as they're all of one type.

A call of your own overloaded .NET method still needs a [cast](delegates.md#delegates) to say which delegate you mean.

## What a method receives

A LINQ method gets a copy of the whole sequence as an array. It never returns for an endless sequence, so `take`
first.

`.Count`, `.LongCount` and `.Any` are different when you call them with no function on a vector, list, map or set.
Lispish answers them from the size of the collection, without a copy.

```lisp
(.Any #{:a :b})
;=> true
```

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
