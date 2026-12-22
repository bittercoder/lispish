# Functions as values

A function is a value, like a delegate in C#. You can pass it to a function, return it and keep it.

`lambda` makes a function without a name. `=>` is a shorter way to write it. Use `(=> x body)` for one parameter, and
`(=> (a b) body)` for several or none.

```lisp
(map (lambda (x) (* x 10)) (list 1 2 3))
;=> (10 20 30)
(map (=> x (* x 10)) (list 1 2 3))
;=> (10 20 30)
((=> (a b) (+ a b)) 1 2)
;=> 3
```

Parameters and scope work as they do for [named functions](functions.md).

## Building functions from functions

`apply` calls a function with the items of a sequence as its arguments. The sequence comes last, and any arguments
before it are passed first.

```lisp
(apply + 1 2 (list 3 4))
;=> 10
```

`partial` returns a function with its first arguments already given. `comp` joins functions, and the rightmost runs
first.

```lisp
(define add-ten (partial + 10))
(add-ten 5)
;=> 15

(define double-then-add (comp add-ten (partial * 2)))
(double-then-add 5)
;=> 20
```

`complement` returns a function with the opposite answer of a predicate.

```lisp
(filter (complement empty?) (list (list 1) () (list 2)))
;=> ((1) (2))
```
