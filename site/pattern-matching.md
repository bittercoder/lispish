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
| Look at properties | `(string s :Length n)` |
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

## How it runs

- The value is evaluated once, and the clauses are tried in order. The names of a pattern are local to its clause, and hide
  other names of the same spelling there.
- A guard is only run when its pattern fits.
- Whether the cases of a union of records are all there is checked before the code runs. Where a union is of .NET types, it
  is checked each time the `match` runs, against the union it is given. See [unions](unions.md).
- [Conditionals](conditionals.md) has `cond` and `case`, which suit a test that is not about the shape of a value.
