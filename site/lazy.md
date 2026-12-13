# Lazy sequences

Like an `IEnumerable<T>` made with `yield return`, a lazy sequence works out its items as they are asked for.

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
