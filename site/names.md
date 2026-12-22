# Defining names

`(define name value)` gives a value a name. It plays the part of a field, or of a local declared with `var`.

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

You don't write a type. Values still have .NET types, and a mistake such as adding a number to a string throws when
that code runs. To define a function, see [Functions](functions.md).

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

## Changing a variable

C# code often changes a local as it goes. Lispish code usually makes a new name instead, or passes the new value to the
[next call](recursion.md).

When you do want to change a variable, `set!` assigns an existing local or global. It throws if the name isn't bound.
`while` repeats its body as long as its test is true, and returns `nil`.

```lisp
(let (i 0 total 0)
  (while (< i 5)
    (set! total (+ total i))
    (set! i (+ i 1)))
  total)
;=> 10

(set! missing 1)
;error> Unbound symbol
```

`set!` also assigns [.NET fields, properties and indexers](classes.md).
