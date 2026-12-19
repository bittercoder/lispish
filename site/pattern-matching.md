# Pattern matching

`(match x pattern result... :else result)` looks at the shape of a value and picks the first clause whose pattern fits it.
Where `cond` asks a series of questions about a value, `match` describes what the value looks like and names its parts at
the same time. The patterns are the same for a number, a string, a .NET object and the case of a [union](unions.md).

| You want to | Write |
|---|---|
| Compare with a value | `0`, `"a"`, `:go`, `nil` |
| Test the type, and name the value | `(long n)`, `(string s)` |
| Take a case of a union apart | `(rect w h)` |
| Look inside | `(boxed (rect w h))` |
| Take a record apart | `(point x y)` |
| Take a list apart | `(list a b)`, `(list first & rest)` |
| Look up dictionary keys | `(dict "name" n)`, for a .NET dictionary |
| Look at properties | `(string s :Length n)` |
| Any kind of number | `(number n)`, `(integer n)` |
| Test with a function | `(? even? n)` |
| Match what a function gives | `(app count 3)` |
| Equal to a value you have | `(== limit)`, `'sym` |
| Several at once, or none | `(and p...)`, `(not p)` |
| Make your own | `defpattern` |
| Accept one of several | `(or (long n) (double n))` |
| Add a test | `pattern :when test result` |
| Accept anything | `_`, or a name to keep it |

## Constants

A number, string, keyword or `nil` fits a value that equals it, which makes `match` a `switch` that reads well:

```lisp
(define (describe n)
  (match n
    0 "none"
    1 "one"
    :else "many"))

(describe 0)
;=> "none"
(describe 7)
;=> "many"
```

`:else` goes last and fits anything. A value that fits no clause, where there is no `:else`, throws `NoMatchingClause`:

```lisp
(match 3
  1 :one
  2 :two)
;error> match: no clause matches 3
```

## Types

`(Type name)` fits a value of that type, and names it. It tests the value's own type, and converts nothing, so a `long` is
not a `double`. This is `typecase` in Common Lisp, or a type pattern in a C# `switch`:

```lisp
(define (kind x)
  (match x
    (long n) (str "the integer " n)
    (double d) (str "the number " d)
    (string s) (str "the text " s)
    nil "nothing"
    :else "something else"))

(kind 5)
;=> "the integer 5"
(kind 2.5)
;=> "the number 2.5"
(kind "hi")
;=> "the text hi"
(kind nil)
;=> "nothing"
(kind (list 1))
;=> "something else"
```

`_` fits and names nothing, for a value that is only being tested.

## Guards

`:when` after a pattern adds a test, which can see the names that the pattern gave. If the test is false, the next clause is
tried, which an `if` in the result cannot do:

```lisp
(define (sign n)
  (match n
    (long x) :when (> x 0) :positive
    (long x) :when (< x 0) :negative
    (long _) :zero
    :else :not-a-number))

(sign 5)
;=> :positive
(sign -2)
;=> :negative
(sign 0)
;=> :zero
(sign "five")
;=> :not-a-number
```

## Alternatives

`(or pattern...)` fits what any of the patterns does, and they share one result. Each has to give the same names, so the
result never meets one that is missing:

```lisp
(match 2.5
  (or (long n) (double n)) (* n 2)
  :else 0)
;=> 5.0
```

## Unions and records

A case of a [union](unions.md) that `defunion` made is written as its constructor is, with a name for each field:

```lisp
(defunion shape
  (circle radius)
  (rect width height)
  (dot))

(define (area s)
  (match s
    (circle r) (* 3 r r)
    (rect w h) (* w h)
    (dot) 0))

(area (rect 3 4))
;=> 12
```

Without `:else`, each case has to be there, and what is missing is an error before the code runs. A clause with a guard does
not count, as it may not fit, so a guarded case needs another clause after it:

```lisp
(defunion shape (circle radius) (rect width height) (dot))

(match (dot)
  (circle r) :when (> r 0) :round
  (rect _ _) :square
  (dot) :point)
;error> match: not exhaustive, missing circle
```

## Looking inside

A pattern can be put where a name would be. This takes apart a union of unions in one clause, where it would need a `match`
inside a `match` otherwise, and a constant can say what a field has to be:

```lisp
(defunion shape (circle radius) (rect width height) (dot))
(defunion wrapper (boxed inner) (nothing))

(define (describe w)
  (match w
    (boxed (circle r)) :when (> r 10) :big-circle
    (boxed (rect 0 _)) :flat
    (boxed (rect _ _)) :box
    (boxed _) :other
    (nothing) :empty))

(describe (boxed (circle 20)))
;=> :big-circle
(describe (boxed (rect 0 5)))
;=> :flat
(describe (boxed (dot)))
;=> :other
(describe (nothing))
;=> :empty
```

Clauses that look inside a case count towards covering it together. `(boxed (circle _))`, `(boxed (rect _ _))` and
`(boxed (dot))` cover `boxed` as `(boxed _)` would, and leaving one out is an error that names `boxed`. A constant, a type
or a property cannot be counted, so only a name covers the field it is in.

## Properties

A type pattern can also look at the properties of the value, as `(Type name :Property pattern...)`. Use `_` where the value
needs no name. Any .NET object works:

```lisp
(match "abc"
  (string _ :Length 3) :three
  :else :other)
;=> :three

(match (new System.Text.StringBuilder "hello")
  (System.Text.StringBuilder sb :Length n) :when (> n 3) (str "long: " n)
  :else "short")
;=> "long: 5"
```

## Records

A record from `defrecord` is matched as a case of a union is, by its constructor, with a pattern for each field in order:

```lisp
(defrecord point (x y))

(define (where p)
  (match p
    (point 0 0) :origin
    (point 0 _) :on-the-y-axis
    (point _ 0) :on-the-x-axis
    (point x y) :when (= x y) :diagonal
    :else :elsewhere))

(where (point 3 3))
;=> :diagonal
(where (point 0 5))
;=> :on-the-y-axis
```

## Lists

`(list pattern...)` fits a sequence with that many items, and each item is matched by its pattern. `&` takes what is left
over, as a sequence, and a pattern can go after it as well as a name. It works for lists, lazy sequences, arrays and any
.NET collection, but not for a string or a dictionary:

```lisp
(define (describe xs)
  (match xs
    (list) :none
    (list x) (str "just " x)
    (list x y) (str x " and " y)
    (list x & more) (str x " and " (count more) " more")))

(describe '())
;=> :none
(describe '(1 2))
;=> "1 and 2"
(describe '(1 2 3 4))
;=> "1 and 3 more"
```

A function over a list reads as its definition does in other languages, with the empty list and the rest as the two cases:

```lisp
(define (total xs)
  (match xs
    (list) 0
    (list x & more) (+ x (total more))))

(total '(1 2 3))
;=> 6
```

`(cons head tail)` is the same as `(list head & tail)`.

## Dictionaries

`(dict key pattern...)` fits a .NET dictionary, such as a `mutable-dict`, that has each key, and matches the value of the key
with its pattern. It does not fit a map written `{...}`: use `get` on one of those. A key is evaluated, so it can be a keyword, a string, a number or a name that holds one. Keys that are not asked about do not matter:

```lisp
(define order (mutable-dict ("customer" "Ann") ("lines" (list 1 2 3))))

(match order
  (dict "customer" name "lines" (list first & _)) (str name " starts with " first)
  :else "not an order")
;=> "Ann starts with 1"
```

## Numbers

A type pattern asks for the exact type, so `(long n)` does not fit `2.5`. `(number n)` fits any number, whatever its type, and
`(integer n)` any whole number:

```lisp
(match 2.5 (number n) (* n 2))
;=> 5.0
(match 5 (number n) (* n 2))
;=> 10
(match 5.5 (integer n) :whole :else :fraction)
;=> :fraction
```

## Tests, functions and values

These patterns are built from what the rest of Lispish already has:

- `(? test pattern...)` fits a value that `test`, a function, says yes to, and then each pattern must fit it too. With no
  pattern it just tests. `(? even? n)` names an even number.
- `(app function pattern)` calls the function on the value and matches what it gives. `(app count 3)` fits a sequence with
  three items, and `(app count n)` names the length.
- `(== expression)` fits a value equal to what the expression gives, so it can use a name from outside the `match`. `'sym` and
  `'(1 2)` fit a symbol or a list as written.
- `(and pattern...)` fits when every pattern fits the same value, which is how a type and a test are used together, and
  `(not pattern)` fits when it does not. `not` can't name anything, since nothing is there to name.

```lisp
(define limit 10)

(define (classify x)
  (match x
    (== limit) :at-the-limit
    (and (integer n) (? even?)) :even
    (and (integer n) (not 7)) :odd-but-not-seven
    (app str "7") :seven
    'unknown :a-symbol
    :else :other))

(classify 10)
;=> :at-the-limit
(classify 4)
;=> :even
(classify 7)
;=> :seven
(classify 9)
;=> :odd-but-not-seven
(classify 'unknown)
;=> :a-symbol
```

## Making your own patterns

`(defpattern name (parameter...) body)` says what a pattern that starts with `name` stands for. The body is evaluated
with the parts of the pattern, as a macro is, and gives another pattern, which can be any of the ones above or one made with
`defpattern`. This is how `(number n)` and `(cons a b)` are written:

```lisp
(defpattern number (p) `(? number? ,p))
```

Anything that can be written with `?`, `app`, `and`, `or` and `not` can be named and used again:

```lisp
(defpattern positive (p) `(and (number ,p) (? (lambda (x#) (> x# 0)))))
(defpattern pair (a b) `(list ,a ,b))

(match '(3 -1)
  (pair (positive a) (positive b)) :both-positive
  (pair (positive a) _) :first-positive
  :else :neither)
;=> :first-positive
```

A pattern made this way works where a name goes, inside a union case or a record, with a guard or in an `or`. Like a macro, it is
known to the `match` that comes after it in the file. `or`, `and`, `not`, `?`, `app`, `==`, `dict`, `list` and `quote` belong to
`match`, and cannot be defined again.

## What has to be covered

A union of records has to have all its cases there, as above. Two other families are checked the same way, because a clause of
each says there is another:

- `true` and `false`.
- the empty sequence `(list)`, and a sequence that has something in it `(list x & rest)` or `(cons x rest)`.

```lisp
(match (> 1 0) true :yes true :also)
;error> match: not exhaustive, missing false
```

```lisp
(match '(1) (list) :empty (list a) :one)
;error> match: not exhaustive, missing (list _ & _)
```

They count together with the fields of a union's cases, so `(flip true)` and `(flip false)` cover a `flip` that has a boolean in
it. A lone clause such as `(list a b)` is taking a value apart and is not checked: it throws `NoMatchingClause` if the value
does not fit. Types, constants and tests cannot be counted, so a `match` of only those still needs `:else`
to be sure of a result.

## How it runs

- The value is evaluated once, and the clauses are tried in order. The names of a pattern are local to its clause, and hide
  other names of the same spelling there.
- A guard is only run when its pattern fits.
- Whether the cases of a union of records are all there is checked before the code runs. Where a union is of .NET types, it
  is checked each time the `match` runs, against the union it is given. See [unions](unions.md).
- [Conditionals](conditionals.md) has `cond` and `case`, which suit a test that is not about the shape of a value.
