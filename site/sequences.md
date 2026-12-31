# Sequences

A sequence is anything you can read one item at a time. The functions that read sequences work on all of these:

- [lists](lists.md) and [lazy sequences](lazy.md)
- [vectors and sets](collections.md), and maps, whose items are entries such as `[:a 1]`
- .NET collections
- records that implement the [`seq` protocol](protocols.md#making-a-record-a-sequence)
- `nil`, which counts as empty

```lisp
(map inc (list 1 2 3))
;=> (2 3 4)
(map inc [1 2 3])
;=> (2 3 4)
(map inc nil)
;=> ()
```

A string isn't a sequence. Call `.ToCharArray` to read its characters.

```lisp
(map identity (.ToCharArray "hi"))
;=> (\h \i)
(first "hi")
;error> first: expected a list
```

## Reading items

`first` returns the first item and `rest` returns the others. `nth` reads by position, counting from 0. It takes a
default for a position past the end.

```lisp
(def letters ["a" "b" "c"])

(first letters)
;=> "a"
(rest letters)
;=> ("b" "c")
(second letters)
;=> "b"
(nth letters 2)
;=> "c"
(last letters)
;=> "c"
(nth letters 9)
;=> nil
(empty? letters)
;=> false
(count letters)
;=> 3
```

`count` also works on strings, and returns 0 for `nil`.

## Working with every item

`map` calls a function on each item. `filter` keeps the items for which a function returns true. `take` and `drop`
work from the front.

```lisp
(def numbers (list 1 2 3 4 5))

(map (fn [x] (* x x)) numbers)
;=> (1 4 9 16 25)
(filter (fn [x] (> x 2)) numbers)
;=> (3 4 5)
(take 2 numbers)
;=> (1 2)
(drop 2 numbers)
;=> (3 4 5)
```

These four return [lazy sequences](lazy.md), whatever you give them.

`map` can take several sequences. It calls the function with one item from each and stops when the shortest ends.

```lisp
(map + (list 1 2 3) (list 10 20 30))
;=> (11 22 33)
(map list (list 1 2 3) (list "a" "b"))
;=> ((1 "a") (2 "b"))
```

`some` returns the first result of a function that isn't `nil` or `false`, or `nil`. `any?` returns `true` if an item
passes, and `every?` if every item does, as it does for an empty sequence.

```lisp
(def numbers (list 1 2 3 4 5))

(some (fn [x] (if (> x 3) (* x 10) nil)) numbers)
;=> 40
(any? (fn [x] (> x 4)) numbers)
;=> true
(every? (fn [x] (> x 1)) numbers)
;=> false
(apply + numbers)
;=> 15
```

`apply` calls a function with the items of a list as its arguments.

## Folding, ranges and joining

`reduce` folds a sequence into one value. It calls the function with the total so far and the next item. Without a
starting value, the first item is the start, and an empty sequence returns `nil`.

```lisp
(reduce + 100 (list 1 2 3))
;=> 106
(reduce + (list 1 2 3))
;=> 6
```

`range` counts up to, but not including, its end. Call it as `(range end)`, `(range start end)` or
`(range start end step)`. With no arguments it never ends, so `take` what you need.

```lisp
(range 3)
;=> (0 1 2)
(range 10 0 -3)
;=> (10 7 4 1)
(take 3 (range))
;=> (0 1 2)
```

`concat`, also called `append`, joins sequences. `flatten` returns the items of lists and vectors nested inside one
another. Sets, maps and strings stay whole.

```lisp
(concat (list 1 2) [3] nil (list 4))
;=> (1 2 3 4)
(flatten (list 1 (list 2 [3 4]) [5]))
;=> (1 2 3 4 5)
```

`remove` drops the items that pass a test. `take-while` stops at the first that fails it, and `distinct` drops repeats.
`mapcat` joins the sequences that a function returns. These are lazy, and `vec` reads a sequence into a vector.

```lisp
(remove odd? [1 2 3 4])
;=> (2 4)
(mapcat (fn [n] [n n]) [1 2])
;=> (1 1 2 2)
(vec (distinct (take-while (fn [n] (< n 3)) [1 2 1 3])))
;=> [1 2]
```

## Sorting and reversing

`sort` returns a list in order, smallest first. You can give it a function that returns `true` if its first argument
goes before its second. Equal items keep their original order.

```lisp
(sort (list 3 1 2))
;=> (1 2 3)
(sort > (list 3 1 2))
;=> (3 2 1)
(sort (list "pear" "apple"))
;=> ("apple" "pear")
```

Without a function, `sort` uses `ordered?`. It compares numbers of any type by size, and other values with their .NET
`CompareTo`. Strings therefore sort by the current culture. A value with no `CompareTo`, such as a keyword, throws.

```lisp
(ordered? 1/2 0.75)
;=> true
(ordered? 2 2)
;=> false
(sort (list :b :a))
;error> cannot order
```

`sort-by` orders items by what a function returns for them.

```lisp
(sort-by count ["ccc" "a" "bb"])
;=> ("a" "bb" "ccc")
```

`reverse` returns a list of the items from last to first. It reads the whole sequence, so don't give it an endless one.

```lisp
(reverse (range 4))
;=> (3 2 1 0)
(reverse nil)
;=> ()
```
