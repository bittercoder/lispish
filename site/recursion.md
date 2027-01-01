# Loops and recursion

`dotimes` counts from 0, and `doseq` visits each item of a sequence. Use them for side effects. `doseq` returns `nil`.
`dotimes` returns `nil` too, unless you give it a result: `(dotimes [i 3 :done] ...)`.

```lisp
(dotimes [i 3]
  (System.Console:WriteLine i))
;out> 0
;out> 1
;out> 2

(doseq [name (list "Ada" "Alan")]
  (System.Console:WriteLine name))
;out> Ada
;out> Alan
```

`while` repeats its body for as long as a test is true, and returns `nil`. Change what the test reads with `set!`.

```lisp
(def n 3)
(while (> n 0)
  (System.Console:WriteLine n)
  (set! n (- n 1)))
;out> 3
;out> 2
;out> 1
```

## for

`for` makes a [lazy sequence](lazy.md) from other sequences, as in Clojure. With two bindings, the second runs all the
way through for each item of the first.

```lisp
(for [x [1 2 3] :when (odd? x)
      y [:a :b]]
  [x y])
;=> ([1 :a] [1 :b] [3 :a] [3 :b])
```

After a binding, `:when` skips items, `:while` stops at the first item that fails, and `:let` names values. `doseq`
takes the same bindings, and runs its body for the effect.

## loop and recur

`loop` names values and runs its body. `recur` goes round again with new values. It takes no stack.

```lisp
(loop [n 5 result 1]
  (if (= n 0)
      result
      (recur (- n 1) (* result n))))
;=> 120
```

`recur` also works in a function with no `loop`, and calls that function again. It has to be in tail position to take
no stack.

## Tail calls

You can also loop by writing a function that calls itself by name.

A call is in **tail position** when it's the last thing a function does. A tail call takes no stack, so it can repeat
any number of times.

```lisp
(defn sum-to [(n :type Integer) (total :type Integer)] :returns Integer
  (if (= n 0)
      total
      (sum-to (- n 1) (+ total n))))

(sum-to 100000 0)
;=> 5000050000
```

These can all be in tail position:

- the branches of `if`, `cond`, `case` and `match`
- the last expression of `let`, `do`, `when`, `unless`, `and` and `or`
- a call made with `apply`
- calls between two functions that call each other

A call inside `try` or `using` can't be in tail position.

In this version of `sum-to`, the addition happens after the recursive call returns. Each call has to wait for the next
one, so it isn't a tail call.

```lisp
(defn sum-to [(n :type Integer)] :returns Integer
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

The browser's stack is much smaller. The limit there is a couple of hundred calls at most, and the error says
`The stack is full`.

You can catch both errors, but it's usually better to avoid them. Carry a running total in a tail call, or use a
sequence function such as `apply` or [`reduce`](sequences.md#folding-ranges-and-joining).

```lisp
(defn length-of [(items :type (Seq Integer)) (so-far :type Integer)] :returns Integer
  (if (empty? items)
      so-far
      (length-of (rest items) (+ so-far 1))))

(length-of (range 1 5001) 0)
;=> 5000
```


