# Pattern matching

`(match value pattern result ...)` picks the first clause whose pattern fits the value, and returns its result. A
pattern describes what the value looks like, and names its parts. `cond` asks a series of questions instead.

```lisp
(defn describe [x]
  (match x
    0 "zero"
    (long n) (str "the integer " n)
    :else "something else"))

(describe 0)
;=> "zero"
(describe 5)
;=> "the integer 5"
(describe "hi")
;=> "something else"
```

The value is evaluated once, and the clauses are tried in order. The names in a pattern only exist in its clause.

## All the patterns

| You want to | Write |
|---|---|
| Compare with a value | `0`, `"a"`, `:go`, `nil` |
| Test the type and name the value | `(long n)`, `(string s)` |
| Accept anything | `_`, or a name to keep it |
| Accept one of several | `(or (long n) (double n))` |
| Take a [union case or record](matching-data.md#unions-and-records) apart | `(rect w h)`, `(point x y)` |
| Take a [list](matching-data.md#lists) apart | `(list a b)`, `(list a & rest)` |
| Look up [dictionary keys](matching-data.md#dictionaries) | `(dict "name" n)` |
| Look at [properties](matching-data.md#properties) | `(string s :Length n)` |
| [Test with a function](custom-patterns.md#testing-the-value) | `(? even? n)` |
| Match [what a function returns](custom-patterns.md#matching-a-result) | `(app count 3)` |
| Compare with [an expression](custom-patterns.md#testing-the-value) | `(== limit)`, `'sym` |
| Combine or negate patterns | `(and p...)`, `(not p)` |
| Any kind of [number](custom-patterns.md#numbers) | `(number n)`, `(integer n)` |
| Name a pattern of your [own](custom-patterns.md#your-own-patterns) | `defpattern` |

## Constants and types

A number, string, character, keyword, `true`, `false` or `nil` fits a value of the same type that equals it. `1` doesn't
fit `1.0`. A name fits anything, so use [`==`](custom-patterns.md#testing-the-value) to compare with a variable.

`:else` fits anything and goes last. Without it, a value that fits no clause throws `NoMatchingClause`.

```lisp
(match 3
  1 :one
  2 :two)
;error> match: no clause matches 3
```

`(Type name)` fits a value of that type and names it, like a type pattern in a C# `switch`. It takes the same values as
a [signature of that type](types.md#types-and-net), so a `long` isn't a `double`. Use `_` in place of the name if you
don't need it.

```lisp
(defn kind [x]
  (match x
    (double _) "a double"
    (string s) (str "the text " s)
    nil "nothing"
    :else "something else"))

(kind 2.5)
;=> "a double"
(kind "hi")
;=> "the text hi"
(kind 2)
;=> "something else"
```

The type can be one that only Lispish has, such as `Integer`, `Keyword` or a name you gave with `deftype`. A `long`
pattern fits a whole number in the range of a `long`, and an `Integer` pattern fits any whole number.

```lisp
(defn size [n]
  (match n
    (long _) "a long"
    (Integer _) "a bigger integer"
    :else "something else"))

(size 10000000000000000000N)
;=> "a bigger integer"
```

## Guards and alternatives

`:when` after a pattern adds a test, called a **guard**. It can use the names from the pattern. If it's false, `match`
tries the next clause.

```lisp
(defn sign [n]
  (match n
    (long x) :when (> x 0) :positive
    (long x) :when (< x 0) :negative
    (long _) :zero
    :else :not-a-number))

(sign 5)
;=> :positive
(sign 0)
;=> :zero
(sign "five")
;=> :not-a-number
```

`(or pattern...)` fits what any of the patterns fits, and they share one result. Each has to bind the same names.

```lisp
(match 2.5
  (or (long n) (double n)) (str "number " n)
  :else 0)
;=> "number 2.5"
```

## Covering every case

Some sets of patterns have to be complete. If a case is missing and there's no `:else`, you get an error when the
`match` is first reached, before any clause is tried. This applies to:

- The cases of a [union](unions.md#matching).
- `true` and `false`.
- The empty list `(list)` and a non-empty one, `(list x & rest)` or `(cons x rest)`.

```lisp
(language :types :loose)   ; strict mode also checks a single clause
(match (> 1 0)
  true :yes)
;=> :yes

(match (> 1 0)
  true :yes
  true :also)
;error> match: not exhaustive, missing false
```

A single clause such as `true` or `(list a b)` isn't checked. It throws `NoMatchingClause` if the value doesn't fit.
[Strict mode](strict-mode-values.md#every-case), which is on by default, does check it before the program runs.

Patterns inside a case count too. The error shows each pattern that nothing fits, with `_` for any value:

```lisp
(defunion expr (lit (n :type Integer)) (add (x :type expr) (y :type expr)))

(match (lit 1)
  (lit n) n
  (add (lit a) (lit b)) (+ a b))
;error> match: not exhaustive, missing (add (lit _) (add _ _)) and (add (add _ _) _)
```

A clause with a guard doesn't count, because it might not fit. Types, constants and tests don't count either, so add
`:else` to a `match` made only of those.

```lisp
(defunion shape (circle radius) (dot))

(match (dot)
  (circle r) :when (> r 0) :round
  (dot) :point)
;error> match: not exhaustive, missing circle
```

A parameter that's declared as some cases of a union, such as `circle`, needs clauses for those cases only.

```lisp
(defunion shape (circle radius) (dot))

(defn radius-of [(c :type circle)] :returns Any
  (match c (circle r) r))

(radius-of (circle 2))
;=> 2
```

`lispish check` and the editor report a missing case without running the program. They also warn about a clause that
never runs, because the clauses before it fit all that it does. In [strict mode](strict-mode-values.md#every-case) they ask
more, from the declared type of the value.

To choose with tests that aren't about the shape of a value, see [`cond` and `case`](conditionals.md#cond-and-case).
