# Lazy sequences

A lazy sequence computes each item when something first reads it, like an `IEnumerable<T>` written with
`yield return`. Unlike an `IEnumerable<T>`, it remembers its items, so each one is computed once.

```lisp
(def squares
  (map (fn [x] (do (println "squaring" x) (* x x)))
       (list 1 2 3)))

(first squares)
;out> squaring 1
;=> 1
(first squares)
;=> 1
```

`map`, `filter`, `take`, `drop`, `concat`, `flatten` and `range` all return lazy sequences. Use `doseq`, not `map`,
when you want something to happen for each item.

An exception from the function is thrown where the item is read, which may be outside your `try`.

```lisp
(def results (map (fn [x] (/ 1 x)) (list 0)))

(first results)
;error> Division by zero
```

## Making your own

`lazy-seq` delays its body until the sequence is first read. The body returns a sequence or `nil`.

A function that calls itself inside `lazy-seq` makes a sequence with no end.

```lisp
(defn numbers-from [(n :type Integer)] :returns (Seq Integer)
  (lazy-seq (cons n (numbers-from (+ n 1)))))

(take 5 (numbers-from 0))
;=> (0 1 2 3 4)
(take 3 (filter (fn [x] (> x 100)) (numbers-from 0)))
;=> (101 102 103)
```

## Endless sequences

Use `take` to get part of an endless sequence. `count`, `last`, `reverse`, `sort` and `reduce` read to the end, so
they never return for one. Printing one shows the first 100 items and then `...`.

A loop that ends in a [tail call](recursion.md) can walk a sequence of any length. Other recursion stops at 10,000
calls deep.

```lisp
(language :types :loose)   ; first returns nil for an empty sequence, and this one has no end
(defn find-over [(limit :type Integer) (items :type (Seq Integer))] :returns Integer
  (if (> (first items) limit)
      (first items)
      (find-over limit (rest items))))

(find-over 100000 (range))
;=> 100001
```
