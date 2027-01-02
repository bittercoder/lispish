# Choices and narrowing

An ID might be a number in one system and text in another, and your function should accept both. A **choice** is a type
that accepts values of any of several types. Write it as `(or A B)`. You pass the number or string itself, with nothing
around it. To use a choice in several places, name it with [`deftype`](shapes.md). In the `match` below, `(long n)` matches an
`Int64` and `(string s)` matches a `String`:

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

A [union](unions.md) has named cases, and each case wraps its value. A choice is only a list of types. A choice inside
another choice becomes one list, and a type listed twice counts once.

This matters when a value can be missing in two ways, such as "not looked up" and "looked up, but not found". A choice
has only one `nil`, so it can't tell them apart. A union can, because `(some (none))` and `(none)` are different
values:

`Option<A>` is a [generic union](generic-unions.md): `A` stands for the type of the value that `some` holds.

```lisp
(defunion Option<A> (none) (some (v :type A)))

(def (found :type (Option (Option Integer))) (some (none)))

(match found
  (some (none)) "found nothing"
  (some (some _)) "found something"
  (none) "didn't look")
;=> "found nothing"
```

To share a choice with C#, use a [union of .NET types](union-types.md).

## Narrowing

When you test a value with something like `string?`, Lispish learns its type. This is called *narrowing*. Here `x` can
be a `String` or an `Integer`. In the first branch it's known to be a `String`, and in the second an `Integer`:

```lisp
(language :types :strict)

(defn size [(x :type (or String Integer))] :returns Integer
  (if (string? x)
    (count x)    ; a String here
    (+ x 1)))    ; an Integer here

(size "tea")
;=> 3
```

Narrowing works in `if`, `when` and `cond`, and in the results of `case`. It also lasts after a `cond` clause that
throws, and after a call to a function declared `:returns Nothing`. It also works after a [`:when` guard](pattern-matching.md#guards-and-alternatives) in `match`
and `receive`, in the result of that clause only. The tests can be `nil?`, `some?`, `matches?`, `=` with a constant, a type test such as `string?`, or the test for a union case. You can combine them with `not`, `and` and `or`.
[Types that are worked out](type-variables.md#types-that-are-worked-out) has more.

A value that can change is different. Suppose you test what a key of a [mutable dictionary](collections.md#mutable-dictionaries)
holds, and then make a call that could write to it. Lispish no longer trusts the test after that call, so look the value
up and test it again.

## Covering every member

If you add a type to a choice, you want to find every `match` that doesn't handle it yet. In
[strict mode](strict-mode-values.md#every-case), `lispish check` and your editor report a `match` on a declared choice that
leaves out one of its types:

```lisp no-run
(language :types :strict)

(deftype Id (or Int64 String))

(defn label [(id :type Id)] :returns String
  (match id
    (long n) (str "number " n)))   ; error: missing String
```

Without strict mode, a missing type isn't reported. If a value then fits no clause, `match` throws `NoMatchingClause`
when the program runs. A missing case of a [union](unions.md#matching) is always an error.
