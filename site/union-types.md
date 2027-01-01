# Unions of .NET types

A [union](unions.md) can be made of types that already exist, like C# 15's `union`. Write the types in place of the
cases. It needs .NET 11.

```lisp
(defunion IntOrText long string)

(.Value (new IntOrText "abc"))
;=> "abc"
(union-value (new IntOrText 5))
;=> 5
```

`(union-value x)` returns what a union holds, or `x` itself if it isn't a union. On .NET 10, `defunion` over types
throws an error that says it needs .NET 11.

## Matching on the type

Write `(Type name)` to match a case type and name the value.

```lisp
(defunion IntOrText long string)

(defn size [(u :type IntOrText)] :returns Integer
  (match u
    (long n) n
    (string s) (count s)))

(size (new IntOrText 5))
;=> 5
(size (new IntOrText "abc"))
;=> 3
```

Every case type has to be there unless you write `:else`. A base class or interface of a case type covers it.

```lisp
(defunion IntOrText long string)

(match (new IntOrText 5)
  (long n) n)
;error> match: not exhaustive, missing String
```

The check happens each time the `match` runs, against the union it was given. One `match` can't mix union cases such as
`(circle r)` with types. It can have a `nil` clause beside the cases, for a value that may be `nil`.

```lisp
(defunion shape (circle r) (dot))

(defn radius [(s :type (or shape nil))] :returns Any
  (match s
    (circle r) r
    (dot) 0
    nil -1))

(radius nil)
;=> -1
```

A union that holds nothing is matched by `nil`. You can also match a value that isn't a union by its type, like
`typecase` in Common Lisp.

```lisp
(defn describe [x]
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

`(typeof Type)` returns the .NET type a name stands for. `(instance? type x)` tests a value against it and converts
nothing, so `(instance? (typeof double) 5)` is `false`.

## Sharing unions with C#

A union that `defunion` makes is a real .NET union. It has the `[Union]` attribute, a constructor for each case type and
a `Value` property, and implements `IUnion`, so C# can switch on it.

```csharp
var name = pet switch
{
    Cat c => c.Name,
    Dog d => d.Name,
};
```

The other direction works too. `match` accepts a union declared in C#, such as `public union Pet(Cat, Dog);`, and any
type with the attribute, a public constructor for each case type and a `Value` property.

## Struct unions

`defunion` makes a class. Its default is a `null` reference, which `nil` matches. Write `:struct` after the name to make
a struct, as C#'s `union` always does. A default struct union holds nothing.

```lisp
(defunion Amount :struct long double)

(.IsValueType (typeof Amount))
;=> true
```

Class and struct unions both keep a value type in a field of its own, without boxing it. Both have `HasValue`, and
`TryGetValue(out T)` for each case type. C# code can use them to read a case without boxing.

```csharp
if (amount.TryGetValue(out long whole)) { /* no allocation */ }
```

`Value` and `match` return the case boxed as `object`.

## Methods and properties

Put methods, properties and statics in `(:members ...)`, with the forms [`defclass`](classes.md) takes. A method's
`this` is the union, so you can match it.

```lisp
(defunion Amount :struct long double
  (:members
    (method Describe [this] string
      (match this
        (long n) (str n " whole")
        (double d) (str d " fractional")))
    (property Kind string (get [this] (if (instance? (typeof long) (union-value this)) "whole" "fractional")))
    (static Of [(n long)] Amount (new Amount n))))

(.Describe (new Amount 3))
;=> "3 whole"
(.Kind (new Amount 1.5))
;=> "fractional"
(.Describe (Amount:Of 4))
;=> "4 whole"
```

As in C#, a union has no fields and no constructors of its own. A property needs a body. To implement an interface, put
`(:implements Interface ...)` inside `(:members ...)`. A [union of records](unions.md#members), such as one with a `(circle radius)`
case, takes `:members` but not `:struct`.
