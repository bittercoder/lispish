# Building strings

# Strings and formatting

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

`str` asks `to-str` how to show each value. Add a method to it for a type of your own.

```lisp
(defrecord money (amount))
(defmethod to-str ((m money)) (str "$" (money-amount m)))

(str "Due: " (money 12))
;=> "Due: $12"
```
