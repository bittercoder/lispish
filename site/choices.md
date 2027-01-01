# Choices and narrowing

A **choice** is a type that takes a value of any of several types, written `(or A B)`. The value isn't wrapped, so you
pass a number or a string as it is. Name a choice with [`deftype`](shapes.md) to use it in several places:

```lisp
(deftype Id (or Int64 String))

(defn label [(id :type Id)]
  (match id
    (long n) (str "number " n)
    (string s) (str "name " s)))

(label 7)
;=> "number 7"
(label "ada")
;=> "name ada"
```

## Choice or union

A [union](unions.md) has named cases that wrap their values. A choice is only the types in it. A choice within a choice
is one flat list, and a type written twice counts once.

So a choice can't tell two `nil`s apart. A union can: `(some (none))` and `(none)` are different values of an
`Option`.

```lisp
(defunion Option<A> (none) (some (v :type A)))

(match (some (none))
  (some (none)) "found nothing"
  (some (some _)) "found something"
  (none) "didn't look")
;=> "found nothing"
```

[Unions of .NET types](union-types.md) make a .NET type from a list of types, for sharing with C#.

## Narrowing

A test says something about the name it tests. The name has the narrower type where the test passed, and what's left
where it failed.

```lisp
(language :types :strict)

(defn size [(x :type (or String Integer))] :returns Integer
  (if (string? x)
    (count x)    ; a String here
    (+ x 1)))    ; an Integer here

(size "tea")
;=> 3
```

This works with `nil?`, `some?`, `matches?`, `=` with a constant and the test of a case, and with `not`, `and` and `or`
of these. It applies to `if`, `when` and `cond`. See [types that are worked out](type-variables.md#types-that-are-worked-out).

## Covering every member

In [strict mode](strict-mode.md#every-case), `lispish check` and your editor ask a `match` on a declared choice to cover
each member:

```lisp no-run
(language :types :strict)

(deftype Id (or Int64 String))

(defn label [(id :type Id)] :returns String
  (match id
    (long n) (str "number " n)))   ; error: missing String
```

A missing member isn't an error without strict mode. A value that fits no clause throws `NoMatchingClause` when the
program runs. A missing case of a [union](unions.md#matching) is always an error.
