# Building strings

Strings are .NET strings, so every method of `System.String` works on them. On top of those there are several ways to
build one: [`$`](interpolation.md), [`format`](format.md) and [`fstr`](fstr.md).

## str and join

`str` puts its arguments together. `nil` adds nothing, which is handy for parts that may be missing.

```lisp
(str "Order " 42 " for " "Ann" nil)
;=> "Order 42 for Ann"
(join ", " (list "a" "b" "c"))
;=> "a, b, c"
```

`println` and `print` write their arguments with spaces between them.

```lisp
(println "total:" 3)
;out> total: 3
```

## Padding

`(pad-left width value)` and `(pad-right width value)` add spaces to the left or the right until the text is `width`
characters long, which lines up columns. A third argument is the character to pad with instead. The value may be
anything, and is turned into text as `str` does it. Text that is already as long as the width is left whole.

```lisp
(pad-left 5 42)
;=> "   42"
(pad-right 6 "ab" #\.)
;=> "ab...."
(pad-left 5 7 #\0)
;=> "00007"
(pad-left 2 "abcd")
;=> "abcd"
```

## Values as they are written

`pr-str` gives the text that would write a value in code: a string keeps its quotes and escapes, and a character its
`#\`. `str` gives the text to show a reader. `pr-str` is useful in messages where `"42"` must not look like `42`.

```lisp
(str "Ada")
;=> "Ada"
(pr-str "Ada")
;=> "\"Ada\""
(println (pr-str (list "1" 1 #\a nil)))
;out> ("1" 1 #\a nil)
```

A .NET object shows only its type, as `#<System.Text.StringBuilder>`.

## Your own types

`str` asks `to-str` how to show each value. Add a method to it for a type of your own.

```lisp
(defrecord money (amount))
(defmethod to-str ((m money)) (str "$" (money-amount m)))

(str "Due: " (money 12))
;=> "Due: $12"
```
