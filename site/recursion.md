# Loops and recursion

`dotimes` counts from 0, and `doseq` visits each item of a sequence. Use them for side effects. Both return `nil`.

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

To compute a value in a loop, write a function that calls itself.

A call is in **tail position** when it's the last thing a function does. A tail call takes no stack, so it can repeat
any number of times.

```lisp
(define (sum-to n total)
  (if (= n 0)
      total
      (sum-to (- n 1) (+ total n))))

(sum-to 100000 0)
;=> 5000050000
```

These can all be in tail position:

- the branches of `if`, `cond` and `case`
- the last expression of `let`, `do`, `when`, `and` and `or`
- a call made with `apply`
- calls between two functions that call each other

A call inside `try` or `using` can't be in tail position.

In this version of `sum-to`, the addition happens after the recursive call returns. Each call has to wait for the next
one, so it isn't a tail call.

```lisp
(define (sum-to n)
  (if (= n 0)
      0
      (+ n (sum-to (- n 1)))))

(sum-to 100)
;=> 5050
```

This is fine for small inputs.

## Recursion that is too deep

Only so many calls can be waiting at once. On your own machine the limit is 10,000, and the error says
`Call depth exceeded 10000`. If each call uses a lot of stack, the stack can run out first, and the error says
`The stack is full`.

The browser's stack is much smaller. The limit there is a couple of hundred calls, and the error says
`The stack is full`.

You can catch both errors, but it's usually better to avoid them. Carry a running total in a tail call, or use a
sequence function such as `apply` or [`reduce`](sequences.md#folding-ranges-and-joining).

```lisp
(define (length-of items so-far)
  (if (empty? items)
      so-far
      (length-of (rest items) (+ so-far 1))))

(length-of (apply list (System.Linq.Enumerable:Range 1 5000)) 0)
;=> 5000
```


