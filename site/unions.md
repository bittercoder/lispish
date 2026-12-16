# Unions

A union is a type that is exactly one of a fixed set of cases, such as a shape that is a circle or a rectangle. It is
like a C# 15 `union`, or a Common Lisp `(or circle rect)`, with the cases kept together so that nothing is missed.

`(defunion name (case field...)...)` defines a [record](records.md) for each case, and `name?` to test for any of them.
`match` takes a value apart.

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

(area (circle 2))
;=> 12
(area (rect 3 4))
;=> 12
(area (dot))
;=> 0
```

Each case is an ordinary record, so it has a constructor, a test and a reader for each field:

```lisp
(defunion shape (circle radius) (rect width height))

(circle 2)
;=> #<circle :radius 2>
(circle-radius (circle 2))
;=> 2
(circle? (rect 1 2))
;=> false
(shape? (rect 1 2))
;=> true
(shape? "a rect")
;=> false
```

## Matching

A clause is a pattern and a result. The pattern is a case with a name for each of its fields, which the result can use.
`_` takes the place of a field you don't need. `:else` stands for every case not written:

```lisp
(defunion shape (circle radius) (rect width height) (dot))

(match (rect 3 4)
  (rect _ h) h
  :else 0)
;=> 4
```

Without `:else`, every case has to be there. What is missing is an error before any of the code runs, so adding a case to
a union shows you each `match` to update:

```lisp
(defunion shape (circle radius) (rect width height) (dot))

(match (circle 1)
  (circle r) r)
;error> match: not exhaustive, missing rect and dot
```

A value that is none of the cases fits no clause, and throws `NoMatchingClause`:

```lisp
(defunion shape (circle radius) (rect width height))

(match 42
  (circle r) r
  (rect w h) w)
;error> match: no clause matches 42
```

A pattern has to name a case, with as many names as the case has fields. The cases of one `match` have to be of one
union, and each can be written once.

## Unions of .NET types

A union can also be made of types that already exist, as C# 15's `union` does. Write the types in place of the cases, with
no fields. It needs .NET 11, where the runtime has union types.

```lisp
(defunion IntOrText long string)

(.Value (new IntOrText "abc"))
;=> "abc"
(union-value (new IntOrText 5))
;=> 5
```

This is a real .NET union, so C# code can use it, and Lispish can use unions that C# makes. A type is a case when it
appears in the pattern as `(Type name)`:

```lisp
(defunion IntOrText long string)

(define (size u)
  (match u
    (long n) n
    (string s) (count s)))

(size (new IntOrText 5))
;=> 5
(size (new IntOrText "abc"))
;=> 3
```

As with the unions of records, each case type has to be there, unless `:else` is. The case types are read from the union
itself, so this is checked for any .NET union, even one that C# made. That is done for the union that the `match` is
given, each time it runs, as the code can't know before then which union that will be. A type that is a base class of the case types, or an
interface they implement, covers them:

```lisp
(defunion IntOrText long string)

(match (new IntOrText 5)
  (long n) n)
;error> match: not exhaustive, missing String
```

A union that holds nothing, which is what a default one does, is matched by `nil`. Anything that is not a union is matched by
its own type, like `typecase` in Common Lisp:

```lisp
(define (describe x)
  (match x
    (long n) "a whole number"
    (string s) "text"
    nil "nothing"
    :else "something else"))

(describe 5)
;=> "a whole number"
(describe nil)
;=> "nothing"
(describe 1.5)
;=> "something else"
```

`(typeof Type)` is the .NET type that a name stands for, and `(union-value x)` is what a .NET union holds, or `x` itself if it
is not one. One `match` is either of the cases of a union of records or of types, not both.

## Names

A case is known by its name alone, so two unions cannot share one, even in different modules. Defining a union again
replaces its cases.

```lisp
(defunion shape (circle radius))
(defunion drawing (circle diameter))
;error> defunion: circle is already a case of shape
```
