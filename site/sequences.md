# Sequences

A sequence is anything that can be read an item at a time: a list, a lazy sequence, a vector, a map (its entries, each a
two item vector), a set, a .NET collection, or `nil`, which counts as empty.

## Lists

Lists are immutable. `cons` adds to the front and returns a new list.

```lisp
(define letters (list "b" "c"))

(cons "a" letters)
;=> ("a" "b" "c")
letters
;=> ("b" "c")
(first letters)
;=> "b"
(rest letters)
;=> ("c")
(second letters)
;=> "c"
(last letters)
;=> "c"
(empty? (list))
;=> true
```

## Working with every item

`map` changes each item and `filter` keeps those that pass a test. `take` and `drop` work from the front. `some`
gives the first true result of a function, and `every?` asks whether all items pass.

```lisp
(define numbers (list 1 2 3 4 5))

(map (=> x (* x x)) numbers)
;=> (1 4 9 16 25)
(filter (=> x (> x 2)) numbers)
;=> (3 4 5)
(take 2 numbers)
;=> (1 2)
(drop 2 numbers)
;=> (3 4 5)
(some (=> x (> x 4)) numbers)
;=> true
(every? (=> x (> x 1)) numbers)
;=> false
(apply + numbers)
;=> 15
```

`map` can take several sequences, and calls the function with one item from each, stopping when the shortest ends.

```lisp
(map + (list 1 2 3) (list 10 20 30))
;=> (11 22 33)
(map list (list 1 2 3) (list "a" "b"))
;=> ((1 "a") (2 "b"))
```

## Folding, ranges and joining

`reduce` folds a sequence into one value. The function is given the total so far and the next item. Give a starting
value first, or leave it out to start with the first item. `range` counts: `(range end)`, `(range start end)` or
`(range start end step)`, stopping before `end`. With no arguments it never stops, so take what you need.

```lisp
(reduce + 0 (list 1 2 3))
;=> 6
(reduce + (list 1 2 3))
;=> 6
(reduce + 0 (range 1 101))
;=> 5050
(range 3)
;=> (0 1 2)
(range 10 0 -3)
;=> (10 7 4 1)
(take 3 (range))
;=> (0 1 2)
```

`concat` (also called `append`) joins sequences into one lazy sequence. `count` says how many items there are, and
works on strings and .NET collections too. `flatten` takes the items out of lists inside lists, and `sort` puts items
in order, or in the order a function gives, such as `>` for largest first.

```lisp
(concat (list 1 2) (list 3) nil (list 4))
;=> (1 2 3 4)
(count (list "a" "b"))
;=> 2
(count "hello")
;=> 5
(flatten (list 1 (list 2 (list 3 4)) 5))
;=> (1 2 3 4 5)
(sort (list 3 1 2))
;=> (1 2 3)
(sort > (list 3 1 2))
;=> (3 2 1)
(sort (list "pear" "apple"))
;=> ("apple" "pear")
```

The order `sort` uses when it is given no function is that of `ordered?`, which says whether its first argument comes
before its second. It compares numbers of any type by size, and other values with their .NET `CompareTo`, so strings
go in the order of the current culture. A value that has no `CompareTo`, such as a keyword, is an error.

```lisp
(ordered? 1/2 0.75)
;=> true
(ordered? "pear" "apple")
;=> false
(ordered? 2 2)
;=> false
```

`reverse` gives a list of the items from last to first. It reads the whole sequence, so it cannot take an endless
one. It does not reverse a string.

```lisp
(reverse (list 1 2 3))
;=> (3 2 1)
(reverse (range 4))
;=> (3 2 1 0)
(reverse nil)
;=> ()
```
