# Functions as values

A function is a value, like a delegate in C#. You can pass it to a function, return it and keep it.

`(fn [parameter...] body...)` makes a function without a name. The parameters go in a vector, which is empty when there
are none.

```lisp
(map (fn [x] (* x 10)) (list 1 2 3))
;=> (10 20 30)
((fn [a b] (+ a b)) 1 2)
;=> 3
```

Parameters and scope work as they do for [named functions](functions.md).

## Short functions

`#(...)` is a short way to write a function that makes one call, as in Clojure. `%` is its argument.

```lisp
(map #(* % 10) [1 2 3])
;=> (10 20 30)
(#(list %1 %2) "tea" "cake")
;=> ("tea" "cake")
```

`%2`, `%3` and so on are the later arguments, up to `%20`. The highest one you write is the number of arguments. `%&` is
a list of the rest.

```lisp
(#(list % %&) 1 2 3)
;=> (1 (2 3))
```

The whole body is one call, so `#(vector % 1)` returns a vector and `#(1 2)` is an error. Write a vector as `[1 2]`.
You can't write a `#()` inside another. Use `fn` for one of them.

A `%` inside a vector, map or set literal is an argument too.

```lisp
(map #(hash-map :id %) [1])
;=> ({:id 1})
(map #(vector {:id %}) [2])
;=> ([{:id 2}])
```

`%.Length` reads a .NET member of the argument, and `%2.Length` of the second one. At the head of the body, it calls a
method, as `(.ToUpper %)` does.

```lisp
(map #(+ 1 %.Length) ["tea" "cake"])
;=> (4 5)
(map #(%.ToUpper) ["tea"])
;=> ("TEA")
```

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
(def add-ten (partial + 10))
(add-ten 5)
;=> 15

(def double-then-add (comp add-ten (partial * 2)))
(double-then-add 5)
;=> 20
```

`complement` returns a function with the opposite answer of a predicate.

```lisp
(filter (complement empty?) (list (list 1) () (list 2)))
;=> ((1) (2))
```
