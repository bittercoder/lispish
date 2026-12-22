# Tests and your own patterns

[`match`](pattern-matching.md) patterns can call your functions to test or transform a value. `defpattern` gives a name
to a pattern you use often.

## Testing the value

`(? test pattern...)` fits when the function `test` returns true for the value, and every pattern after it fits too.
`(? even? n)` names an even number.

`(== expression)` fits a value equal to the expression, so it can use a variable from outside the `match`. `'sym` and
`'(1 2)` fit that symbol or list.

```lisp
(define limit 10)

(define (classify x)
  (match x
    (== limit) :at-the-limit
    (? string?) :text
    'unknown :a-symbol
    :else :other))

(classify 10)
;=> :at-the-limit
(classify "a")
;=> :text
(classify 'unknown)
;=> :a-symbol
```

`(and pattern...)` fits when every pattern fits the same value. Use it to combine a type and a test. `(not pattern)`
fits when the pattern doesn't, and it can't bind names.

```lisp
(define (classify x)
  (match x
    (and (long n) (? even?)) :even
    (and (long n) (not 7)) :odd-but-not-seven
    (long _) :seven
    :else :not-a-long))

(classify 4)
;=> :even
(classify 9)
;=> :odd-but-not-seven
(classify 7)
;=> :seven
```

## Matching a result

`(app function pattern)` calls the function on the value and matches what it returns. `(app count 3)` fits a sequence
of three items.

```lisp
(match (list 1 2)
  (app count 0) "empty"
  (app count n) (str n " items"))
;=> "2 items"
```

## Numbers

A type pattern needs the exact type, so `(long n)` doesn't fit `2.5`. `(number n)` fits a number of any type, and
`(integer n)` any integer type. Neither fits a [complex number](numbers.md#common-lisp-spellings), and `(integer n)`
doesn't fit `2.0`.

```lisp
(match 2.5
  (integer n) "whole"
  (number n) (str n " has a fraction"))
;=> "2.5 has a fraction"
```

## Your own patterns

`(defpattern name (parameter...) body)` defines a pattern that begins with `name`. Like a macro, the body receives the
parts as they're written, and returns another pattern. `number` is defined this way.

```lisp
(defpattern positive (p) `(and (number ,p) (? (lambda (x#) (> x# 0)))))
(defpattern two (a b) `(list ,a ,b))

(match '(3 -1)
  (two (positive a) (positive b)) :both-positive
  (two (positive a) _) :first-positive
  :else :neither)
;=> :first-positive
```

Define a pattern before the `match` that uses it. You can't redefine `or`, `and`, `not`, `?`, `app`, `==`, `dict`,
`list` or `quote`.
