# S-expressions

Lisp code is written as **s-expressions**. An s-expression is either a single value, such as `42`, `"tea"` or a name, or
a list of s-expressions in parentheses, separated by spaces.

Square brackets write a [vector](collections.md#vectors), a list-like value. Forms that name things, such as `defn` and
`let`, take the names in one.

Calls, operators, `if` and declarations are all written as lists, with the thing to do first:

```lisp
(+ 1 2 3)
;=> 6
(str "tea" " and " "cake")
;=> "tea and cake"
```

## Reading a list

The first item of a list says what to do, and the rest are what to do it with. Read `(max 3 7)` as "the max of 3 and 7".

Operators are functions, so `+` comes first too and takes as many arguments as you give it. There's no operator
precedence to remember, because the parentheses say what happens first.

```lisp
(* (+ 2 3) 4)
;=> 20
(+ 2 (* 3 4))
;=> 14
```

## Nesting

An argument can be another list. Read from the inside out.

When a line gets long, break it and indent so that the arguments line up. The indentation shows the shape, and your
editor can match the parentheses for you.

```lisp
(System.Math:Max
  (+ 10 5)
  (* 2 6))
;=> 15
```

## Commas

A comma is whitespace. You can use one to group the parts of a long line.

```lisp
(def prices {:tea 3, :cake 5})

(+ (:tea prices), (:cake prices))
;=> 8
```

The commas in a .NET type name such as `Dictionary<String,Int32>` are part of the name. Write it without spaces.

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
