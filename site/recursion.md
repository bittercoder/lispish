# Loops and recursion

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

That is fine for small inputs.

## Recursion that is too deep

A call that is not in tail position waits for the one inside it, and only so many
can wait. On your own machine the limit is 10,000, and the error says `Call depth exceeded 10000`, or
`The stack is full` if each call uses so much of the stack that it runs out first. In the browser the stack is much
smaller: the limit is a couple of hundred, and the error says `The stack is full`. Both can be caught, but the fix is
usually to carry a running total in a tail call, or to use a sequence function such as `apply` or a [`reduce`](sequences.md#working-with-every-item) of your own.

```lisp
(define (length-of items so-far)
  (if (empty? items)
      so-far
      (length-of (rest items) (+ so-far 1))))

(length-of (apply list (System.Linq.Enumerable:Range 1 5000)) 0)
;=> 5000
```
