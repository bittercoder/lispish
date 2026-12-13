# Functions as values

A function is a value, like a delegate in C#: it can be passed, returned and kept.

`lambda` makes a function without a name. `=>` is a shorter way to write it: `(=> x body)` for one parameter,
`(=> (a b) body)` for several.

```lisp
(map (lambda (x) (* x 10)) (list 1 2 3))
;=> (10 20 30)
(map (=> x (* x 10)) (list 1 2 3))
;=> (10 20 30)
((=> (a b) (+ a b)) 1 2)
;=> 3
```

`apply` calls a function with the items of a list as its arguments. `partial` fixes the first arguments, `comp`
joins functions (the rightmost runs first) and `complement` negates a predicate.

```lisp
(apply + 1 2 (list 3 4))
;=> 10

(define add-ten (partial + 10))
(add-ten 5)
;=> 15

(define double-then-add (comp add-ten (partial * 2)))
(double-then-add 5)
;=> 20

(filter (complement empty?) (list (list 1) () (list 2)))
;=> ((1) (2))
```
