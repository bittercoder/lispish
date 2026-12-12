# Sequences

A sequence is anything that can be read an item at a time: a list, a lazy sequence, a .NET collection, or `nil`,
which counts as empty.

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

`map` takes one sequence only.

There is no built-in `reduce` or `range`. They are short to write:

```lisp
(define (reduce f total items)
  (if (empty? items)
      total
      (reduce f (f total (first items)) (rest items))))

(define (range from to)
  (lazy-seq
    (when (< from to)
      (cons from (range (+ from 1) to)))))

(reduce + 0 (range 1 101))
;=> 5050
```

## Using LINQ

.NET's LINQ methods work on lists and lazy sequences once you `(import System.Linq)`.

```lisp
(import System.Linq)

(define numbers (list 3 1 2))

(.Sum numbers)
;=> 6
(.Max numbers)
;=> 3
(.Aggregate numbers 0 +)
;=> 6
(map identity (.OrderBy numbers identity))
;=> (1 2 3)
(map identity (.Reverse numbers))
;=> (2 1 3)
```

A .NET result such as that of `.OrderBy` is shown as an object. Passing it through `(map identity ...)` shows its
items.

## Lazy sequences

`map`, `filter`, `take` and `drop` do their work only when an item is asked for, and only once.

```lisp
(define squares
  (map (=> x (do (System.Console:WriteLine x) (* x x)))
       (list 1 2 3)))

(first squares)
;out> 1
;=> 1
(first squares)
;=> 1
```

So use `doseq`, not `map`, when you want something to happen for each item.

`lazy-seq` makes your own. Its body runs when the sequence is first read, and returns a sequence or `nil`. That
allows sequences with no end; take what you need from them.

```lisp
(define (numbers-from n)
  (lazy-seq (cons n (numbers-from (+ n 1)))))

(take 5 (numbers-from 0))
;=> (0 1 2 3 4)
(take 3 (filter (=> x (> x 100)) (numbers-from 0)))
;=> (101 102 103)
```

Walking a sequence with tail calls does not use up the stack, however long it is.

## Sets and dictionaries

There are no map or set literals. Use .NET's `Dictionary` and `HashSet`, giving the types of their items in `<>`.
Unlike lists, these can be changed.

```lisp
(define ages (new System.Collections.Generic.Dictionary<System.String,System.Int64>))
(set! (.Item ages "Ada") 36)
(set! (.Item ages "Alan") 41)

(.Item ages "Ada")
;=> 36
(.ContainsKey ages "Grace")
;=> false
(.Count ages)
;=> 2
(map (=> pair (.Key pair)) ages)
;=> ("Ada" "Alan")
```

Asking `.Item` for a key that is not there is an error.

A set holds each item once. Give it a list to start with.

```lisp
(define tags (new System.Collections.Generic.HashSet<System.String> (list "a" "b" "a")))

(.Count tags)
;=> 2
(.Contains tags "b")
;=> true
(.Add tags "c")
;=> true
(.Add tags "a")
;=> false
(map identity tags)
;=> ("a" "b" "c")
```

The sequence functions work on any .NET collection, and give lazy sequences rather than changing it. A string is not
treated as a sequence; use `.ToCharArray` to get its characters.

```lisp
(map identity (.ToCharArray "hi"))
;=> (#\h #\i)
```
