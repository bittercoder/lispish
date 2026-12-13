# Sequences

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
