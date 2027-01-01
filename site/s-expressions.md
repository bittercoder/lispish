# S-expressions

C# writes a method call, an operator and an `if` statement in three different ways. Lisp writes all of them the same
way, so there's one shape to learn.

Lisp code is written as **s-expressions**. An s-expression is either a single value, such as `42`, `"tea"` or a name, or
a list of s-expressions in parentheses, separated by spaces. When a list calls something, what to call comes first:

```lisp
(+ 1 2 3)
;=> 6
(str "tea" " and " "cake")
;=> "tea and cake"
```

## Reading a list

The first item of a list says what to do. The rest are its *arguments*, the values to do it with. Read `(max 3 7)` as
"the max of 3 and 7".

Operators are functions, so `+` comes first too and takes as many arguments as you give it. There's no operator
precedence to remember, because the parentheses say what happens first.

```lisp
(* (+ 2 3) 4)
;=> 20
(+ 2 (* 3 4))
;=> 14
```

## Nesting

An argument can be another list. Read from the inside out. Here the sum and the product are worked out first, and
`max` picks the larger result.

When a line gets long, break it and indent so that the arguments line up. The indentation shows the shape, and your
editor can match the parentheses for you.

```lisp
(max
  (+ 10 5)
  (* 2 6))
;=> 15
```

## Commas

A comma counts as a space. You can use one to group the parts of a long line.

In this example, `(def name value)` gives a value a name. Braces write a
[map](collections.md#maps-and-sets), which holds values under keys such as `:tea`. `(:tea prices)` looks up `:tea`.

```lisp
(def prices {:tea 3, :cake 5})

(str (:tea prices), " and ", (:cake prices))
;=> "3 and 5"
```

You can also name .NET types. The commas in a .NET type name such as `Dictionary<String,Int32>` are part of the name. Write it without spaces.

## Square brackets

Square brackets write a [vector](collections.md#vectors): a fixed run of values that you read by position.

```lisp
[1 (+ 1 1) 3]
;=> [1 2 3]
```

Some code uses brackets to list new names. In `(let [x 1 y 2] (+ x y))`, `x` is 1 and `y` is 2 while `(+ x y)` runs.

```lisp
(let [x 1 y 2]
  (+ x y))
;=> 3
```

## Names

A name can use characters such as `-`, `?`, `!`, `*` and `>`. `add-tax`, `empty?` and `->`
are each one name. [Naming conventions](naming-conventions.md) says what they mean.

This is why spaces matter. `(- a b)` subtracts, while `a-b` is a name.

```lisp
(def a 10)
(def b 3)
(def a-b 100)

(- a b)
;=> 7
a-b
;=> 100
```
