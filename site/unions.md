# Unions

A union is a type that is exactly one of a fixed set of cases, such as a shape that is a circle or a rectangle. It is
like a C# 15 `union`, or a Common Lisp `(or circle rect)`, with the cases kept together so that nothing is missed.

`(defunion name (case field...)...)` defines a [record](records.md) for each case, and `name?` to test for any of them.
`match` takes a value apart. A runnable program that uses all of it is in `examples/unions/unions.lsp`.

## Unions in other languages

| Language | How a value is one of several things |
|---|---|
| Common Lisp | `(deftype id () '(or integer string))` names a union of types, and `etypecase` takes a value apart, failing at run time if no case fits. |
| Clojure | There is no union type. A protocol with a record for each case, or a map with a tag that `case` or `condp` reads, does the job, and nothing checks that every case is handled. `clojure.spec` can say `(s/or ...)`, at run time. |
| C# 15 | `union Pet(Cat, Dog, Bird)` makes a type that holds one of its case types. The compiler checks that a `switch` covers each. |
| Lispish | Both: `defunion` over cases with fields is a closed set of records, as in F# or Rust, and over types it is C# 15's union. `match` checks that each case is there. |

A union of records is all Lispish, and works on any .NET. A union of types is a .NET union, which needs .NET 11.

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

A case with no fields is written `(dot)`, with its parentheses. A common use is a value that is either a result or the
reason there is none:

```lisp
(defunion result
  (ok value)
  (failure reason))

(define (parse-age text)
  (try (ok (int:Parse text))
    (catch System.FormatException e (failure (str text " is not a number")))))

(define (describe r)
  (match r
    (ok age) (str "age " age)
    (failure why) why))

(describe (parse-age "42"))
;=> "age 42"
(describe (parse-age "x"))
;=> "x is not a number"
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

## Guards, alternatives and nesting

`:when` after a pattern adds a test, which sees the names of the pattern. If it is false, the next clause is tried:

```lisp
(defunion shape (circle radius) (rect width height) (dot))

(match (rect 3 3)
  (rect w h) :when (= w h) :square
  (rect _ _) :rect
  :else :other)
;=> :square
```

`(or pattern...)` shares one result between patterns, which all have to bind the same names:

```lisp
(defunion shape (circle radius) (rect width height) (dot))

(match 2.5
  (or (long n) (double n)) n
  :else 0)
;=> 2.5
```

A field of a case, or the name of a type, can be a pattern itself, and a number, string or keyword fits what equals it:

```lisp
(defunion shape (circle radius) (rect width height) (dot))
(defunion wrapper (boxed inner) (nothing))

(match (boxed (rect 0 4))
  (boxed (circle r)) r
  (boxed (rect 0 h)) h
  (boxed _) -1
  (nothing) 0)
;=> 4
```

A type pattern can look at properties too, as `(Type name :Property pattern...)`, with `_` where the value needs no name:

```lisp
(match "abc"
  (string _ :Length 3) :three
  :else :other)
;=> :three
```

A bare name matches anything and binds it. A clause with a `:when`, or a constant, a type or a property inside it, does not count towards every case being there, as in C#.
Clauses that look inside a case do count together: `(boxed (circle _))`, `(boxed (rect _ _))` and `(boxed (dot))` cover `boxed`,
as `(boxed _)` would, and leaving one out is an error that says `boxed` is missing.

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

## Using .NET unions from both sides

A union that C# 15 makes, with `public union Pet(Cat, Dog);`, is matched in the same way, by the types of its cases. Anything
with the `[System.Runtime.CompilerServices.Union]` attribute, a public constructor taking each case, and a `Value` property is
a union, which includes unions that a library wrote by hand. A union that `defunion` made has the attribute, a constructor for each
case and `Value`, and implements `System.Runtime.CompilerServices.IUnion`, so C# takes it for a union by the same rule:

```csharp
var name = pet switch
{
    Cat c => c.Name,
    Dog d => d.Name,
};
```

`defunion` makes a class unless it is asked for a struct, as C#'s `union` always makes one:

- A class's default is a `null` reference, which `nil` matches, as it does a union made with `null` in it.
- Write `:struct` to make a struct, which holds nothing until it is given a case, and whose default is that.

## Structs, and reading a case without boxing

```lisp
(defunion Amount :struct long double)

(.IsValueType (typeof Amount))
;=> true
```

A case that is a value type is kept as itself, in a field of its own, rather than boxed into one `object`. C# 15 has members
for reading a union that way, which a union can give and `defunion` always does: `HasValue` is whether it holds anything, and
`TryGetValue(out T)`, for each case type, says whether it holds that case and gives it. C# code can use them in place of
`Value`, which has to box:

```csharp
if (amount.TryGetValue(out long whole)) { /* no allocation */ }
```

`Value` and `match` still work, and give the case boxed as `object`, as for any other union. Both a struct and a class union
have all of this.

## A union's body

A union can have methods, properties and statics, as the body of C# 15's union does. Write them as `(:members ...)`, with
the forms that `defclass` takes. A method's `this` is the union itself, so it can be matched:

```lisp
(defunion Amount :struct long double
  (:members
    (method Describe (this) string
      (match this
        (long n) (str n " whole")
        (double d) (str d " fractional")))
    (property Kind string (get (this) (if (instance? (typeof long) (union-value this)) "whole" "fractional")))
    (static Of ((n long)) Amount (new Amount n))))

(.Describe (new Amount 3))
;=> "3 whole"
(.Kind (new Amount 1.5))
;=> "fractional"
(.Describe (Amount:Of 4))
;=> "4 whole"
```

A method of a struct union is given a copy of it, which is no loss, as a union has no fields to change.

As in C#, a union has no fields and no constructors of its own, so a property needs a body, and the cases are its
constructors. A `(:implements Interface ...)` clause is allowed. A union of records has no body, as each case is a record,
which can be given what a record can.

## Closed hierarchies

C# 15's `closed class` is an abstract class that only the assembly that has it can extend, so a `switch` on it can know every
case. Lispish has it as a clause of `defclass`:

```lisp
(defclass Vehicle (:closed))
(defclass Car (:extends Vehicle))
(defclass Bike (:extends Vehicle))

(define (wheels v)
  (match v
    (Car c) 4
    (Bike b) 2))

(wheels (new Bike))
;=> 2
```

A closed class is abstract and carries C#'s `IsClosedTypeAttribute`, so C# 15 treats it as closed. Only the module that defines it
can extend it, as only its assembly can in C#, and where a case is closed itself, `match` is satisfied by its own cases. As
for a union, `match` checks the cases when it runs: leaving out `Bike` above is an error that says "missing Bike", and `:else`
or a pattern for `Vehicle` itself covers the rest. A closed class that C# made works the same way, matching on the
subclasses of its assembly, but Lispish cannot extend it, as it is not in that assembly.

C# 15 has no closed enums, which the compiler rejects, so there is nothing for Lispish to make.

## What to know

- A case is known by its name alone, so two unions of records cannot share one, even in different modules. A union of types
  has no such limit, as a type can be in any number of unions.
- Where a `match` is of a union of records, its cases are checked before it runs. Where it is of types, they are checked each
  time it runs, against the union that it is given, as the code can't know which that will be. A `match` that is never run is
  never checked.
- `typeof`, `union-value`, `union-missing` and `instance?` are what a `match` of types is made of. `(instance? (typeof long) 5)`
  is `true`, and unlike `as`, `(instance? (typeof double) 5)` is `false`: a type is tested, and nothing is converted.
- A closed class needs .NET 11, as a union of types does.
- `typeof` and `defunion-types` are special forms, so they can no longer be used as names.
- On .NET 10, where `-p:LispishFramework=net10.0` builds it, a union of records works and a union of types is an error that
  says so. The pages in this site that use them are not run there.

## Names

A case is known by its name alone, so two unions cannot share one, even in different modules. Defining a union again
replaces its cases.

```lisp
(defunion shape (circle radius))
(defunion drawing (circle diameter))
;error> defunion: circle is already a case of shape
```
