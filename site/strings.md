# Building strings

Lispish strings are .NET strings, so you can call any `System.String` method on them. To build one from values, start
with `str`.

```lisp
(str "Order " 42 " for " "Ann")
;=> "Order 42 for Ann"
```

Pick another when you need more than that:

| Use | For |
| --- | --- |
| `str`, `join` | putting values together |
| [`$`](interpolation.md) | a template with expressions in it, like `$"..."` in C# |
| [`format`](format.md) | a .NET format string with numbered arguments |
| [`fstr`](fstr.md) | loops and conditions inside the string |
| [`cj-format`, `cl-format`](format.md#cj-format) | Clojure or Common Lisp directives |

## str and join

`str` puts its arguments together. `nil` adds nothing, which helps with parts that may be missing. Numbers are written
the same way whatever the culture of the machine. A `Double` keeps its point, so `6.0` doesn't look like the integer
`6`.

```lisp
(str "Ann" nil " owes " 2.5)
;=> "Ann owes 2.5"
(str 6.0)
;=> "6.0"
(str (list 1 "a"))
;=> "(1 \"a\")"
```

`join` puts together the items of a collection, with an optional separator first.

```lisp
(join ", " (list "a" "b" "c"))
;=> "a, b, c"
(join (list "a" "b"))
;=> "ab"
```

`println` and `print` write their arguments with spaces between them. Unlike `str`, they write `nil` as `nil`.

```lisp
(println "total:" 3 nil)
;out> total: 3 nil
```

## Padding

Use `pad-left`, `pad-right` or `center` to line up columns. Each takes a width and a value, and adds spaces until the
text is that wide. A third argument is a character to pad with instead.

```lisp
(pad-left 5 42)
;=> "   42"
(pad-right 6 "ab" \.)
;=> "ab...."
(center 6 "ab" \*)
;=> "**ab**"
(pad-left 2 "abcd")
;=> "abcd"
```

The value can be anything, and is turned into text as `str` does it. Text that's already wider is left whole.

## Values as they are written

`pr-str` returns the text that would write a value in code. With several values, it puts a space between them. A string keeps its quotes and a character keeps its `\`.

```lisp
(str "Ada")
;=> "Ada"
(pr-str "Ada")
;=> "\"Ada\""
(println (pr-str (list "1" 1 \a nil)))
;out> ("1" 1 \a nil)
```

Use it in messages where `"42"` must not look like `42`. `pr-str` shows a .NET object as its type, such as
`#<System.Text.StringBuilder>`, while `str` calls its `ToString`.

## Your own types

`str` calls `to-str` on each value. Add a method to it to choose how your own type is shown.

```lisp
(defrecord money [amount])
(defmethod to-str [(m money)] (str "$" (:amount m)))

(str "Due: " (money 12))
;=> "Due: $12"
```

`join`, `println`, padding and `fstr` use your method too. `format` and `$` don't, and neither does a value inside a
list.
