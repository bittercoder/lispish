# Pipelines

Nested calls read from the inside out. Pipelines let you write the steps in the order they happen, much as a chain of LINQ methods does.

`->` passes a value through a series of calls as the first argument of each, and `->>` as the last.

```lisp
(-> 10 (- 1) (/ 3))
;=> 3
(->> (list 1 2 3 4)
     (filter (=> x (> x 1)))
     (map (=> x (* x x))))
;=> (4 9 16)
```
