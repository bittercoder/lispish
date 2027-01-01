# Forms for C# developers

Every Lispish form returns a value: there are no statements, only expressions. [Forms and evaluation](forms.md) has the
rules for how a form runs.

## One if

`if` returns a value, so it does the job of both C#'s `if` statement and its `?:` operator.

```compare csharp
var total = 250;
var size = total > 100 ? "large" : "small";
---
(def total 250)
(def size (if (> total 100) "large" "small"))
size
;=> "large"
```

## No return

A function returns the value of its last form, so there's no `return`. `(n :type Integer)` is written where C# has
`int n`.

```compare csharp
int Double(int n)
{
    return n * 2;
}
---
(defn double [(n :type Integer)]
  (* n 2))
(double 4)
;=> 8
```

## Keywords and special forms

*Special forms* such as `if` and `def` play the part of C#'s keywords. Unlike C#'s keywords, you can add forms of
your own with [macros](macros.md).
