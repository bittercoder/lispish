# Defining names

## define

`(define name value)` gives a value a name. It plays the part of a field or a local declared with `var`.

```csharp
var price = 20;
var total = price * 3;
```

```lisp
(define price 20)
(define total (* price 3))
total
;=> 60
```

No types are written. Values still have .NET types, and a mistake such as adding a number to a string is found when
that code runs.

## let

`let` makes names that last only as long as its body. The names and values go in pairs, and each value can use the
names before it.

```csharp
{
    var price = 20;
    var total = price * 3;
    return total + 5;
}
```

```lisp
(let (price 20
      total (* price 3))
  (+ total 5))
;=> 65
```

## Names are not variables you reassign

C# code often changes a local as it goes. In Lispish a local cannot be assigned to: make a new name, or pass the new
value on to a [function](recursion.md). When a changing variable is really what you want, `set!` assigns an existing
local or global (it is an error if the name is not bound), and `while` repeats its body as long as its test is true:

```lisp
(let (i 0 total 0)
  (while (< i 5)
    (set! total (+ total i))
    (set! i (+ i 1)))
  total)
;=> 10
```

`while` gives `nil`. `set!` also assigns .NET fields, properties and indexers, as in [classes](classes.md).

```lisp
(let (price 20
      price-with-tax (* price 1.15M))
  price-with-tax)
;=> 23.00M
```
