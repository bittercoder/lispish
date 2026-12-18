# Conditionals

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

To choose by the shape of a value, and name its parts as well, see [pattern matching](pattern-matching.md).
