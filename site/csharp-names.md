# Names for C# developers

`(def name value)` plays the part of a field, or of a local declared with `var`. [Defining names](names.md) covers
the rules.

```compare csharp
var price = 20;
var total = price * 3;
---
(def price 20)
(def total (* price 3))
total
;=> 60
```

You don't have to write a type. Values still have .NET types, and a mistake such as adding a number to a string throws
when that code runs. [Types for C# developers](csharp-types.md) shows how to declare them.

## Blocks

`let` does the job of a block with local variables. Its names and values go in pairs inside square
brackets. It returns the value of its last form.

```compare csharp
{
    var price = 20;
    var total = price * 3;
    return total + 5;
}
---
(let [price 20
      total (* price 3)]
  (+ total 5))
;=> 65
```

## Changing a variable

C# code often changes a local as it goes. Lispish code usually makes a new name instead, or passes the new value to the
[next call](recursion.md). `set!` is there when you do want to assign.

```compare csharp
var total = 0;
total += 5;
---
(def total 0)
(set! total (+ total 5))
total
;=> 5
```
