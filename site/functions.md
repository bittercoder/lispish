# Functions and control flow

## Defining functions

`(define (name parameter...) body...)` defines a function. It returns the value of the last expression in its body;
there is no `return`.

```lisp
(define (area width height)
  (* width height))

(area 3 4)
;=> 12
(area 3)
;error> takes 2 argument(s) but was given 1
```

`define` also gives a name to any other value: `(define name expression)`. The names of predicates usually end in
`?`.

A parameter after `&` collects the remaining arguments into a list. There are no optional or named parameters.

```lisp
(define (report title & items)
  (list title items))

(report "Fruit" "apple" "pear")
;=> ("Fruit" ("apple" "pear"))
(report "Nothing")
;=> ("Nothing" ())
```

## Functions as values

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

## Local names and scope

`let` binds names for the length of its body. Each value can use the names before it.

```lisp
(let (price 20
      total (* price 3))
  (+ total 5))
;=> 65
```

A `define` inside a function makes a local name too. A function sees the names around the place where it was
written, and keeps them after that code has finished.

```lisp
(define (make-adder n)
  (lambda (x) (+ x n)))

(define add-three (make-adder 3))
(add-three 4)
;=> 7
```

A name is looked up when the code runs, so a function may use one that is defined after it, and sees a global that
has since been redefined.

```lisp
(define (greet) greeting)
(define greeting "Hello")
(greet)
;=> "Hello"
(define greeting "Hi")
(greet)
;=> "Hi"
```

Local variables cannot be assigned to. `set!` is only for .NET fields, properties and indexers. To carry a changing
value, pass it to the next call, as below.

## Conditionals

`if` takes a test, what to do if it is true, and optionally what to do if not. Only `false` and `nil` are false.
`when` and `unless` have no else, and can have several expressions in the body.

```lisp
(if (> 2 1) "yes" "no")
;=> "yes"
(if false "yes")
;=> nil

(when (> 2 1)
  (System.Console:WriteLine "checking")
  "done")
;out> checking
;=> "done"
```

`cond` tries tests in order. Use `:else`, which is true like any keyword, for the last one.

```lisp
(define (size n)
  (cond (< n 10) "small"
        (< n 100) "medium"
        :else "large"))

(map size (list 5 50 500))
;=> ("small" "medium" "large")
```

`case` compares a value with constants. A list of constants matches any of them, and a final expression on its own
is the default. Without one, a value that matches nothing is an error.

```lisp
(define (describe n)
  (case n
    0 "none"
    (1 2) "a few"
    "many"))

(map describe (list 0 2 9))
;=> ("none" "a few" "many")
(case 9 0 "none")
;error> no clause matches 9
```

`and` and `or` stop as soon as the answer is known, and give the value that decided it.

```lisp
(or nil "fallback")
;=> "fallback"
(and 1 2)
;=> 2
(and false (/ 1 0))
;=> false
```

`if-let` and `when-let` name a value and test it at the same time.

```lisp
(define (first-big numbers)
  (if-let (n (some (=> x (when (> x 10) x)) numbers))
    n
    "none"))

(first-big (list 3 30 4))
;=> 30
(first-big (list 1 2))
;=> "none"
```

`do` groups several expressions into one and gives the last value, for places such as the branches of `if`.

## Pipelines

`->` passes a value through a series of calls as the first argument of each, and `->>` as the last.

```lisp
(-> 10 (- 1) (/ 3))
;=> 3
(->> (list 1 2 3 4)
     (filter (=> x (> x 1)))
     (map (=> x (* x x))))
;=> (4 9 16)
```

## Loops and recursion

`dotimes` counts from 0, and `doseq` visits each item of a sequence. Both are for side effects and give `nil`.

```lisp
(dotimes (i 3)
  (System.Console:WriteLine i))
;out> 0
;out> 1
;out> 2

(doseq (name (list "Ada" "Alan"))
  (System.Console:WriteLine name))
;out> Ada
;out> Alan
```

To compute something in a loop, write a function that calls itself. A call in **tail position** is the last thing a
function does, and takes no stack, so this can go on for any number of steps.

```lisp
(define (sum-to n total)
  (if (= n 0)
      total
      (sum-to (- n 1) (+ total n))))

(sum-to 100000 0)
;=> 5000050000
```

The branches of `if`, `cond` and `case`, the last expression of `let`, `do`, `when` and `and` or `or`, and a call
made with `apply` can all be in tail position. So can calls between two functions that call each other. A call
inside `try` or `using` cannot.

In the next version the addition happens after the recursive call returns, so each call waits for the one inside it.

```lisp
(define (sum-to n)
  (if (= n 0)
      0
      (+ n (sum-to (- n 1)))))

(sum-to 100)
;=> 5050
```

That is fine for small inputs, but such calls can nest only about 180 deep in the browser, and far fewer in async
functions. On your own machine the limit is 10,000. Going past it is an error. When the input may be large, carry a
running total as above.
