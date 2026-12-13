# Strings and formatting

Strings are .NET strings, so every method of `System.String` works on them. On top of those there are several ways to
build one.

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

## fstr: strings from forms

`fstr` is `str` with directives, which are lists that start with a keyword. There is no syntax to learn inside a
string: the parts are ordinary forms, so they nest, and your editor understands them.

```lisp
(define name "Ann")
(define total 1234.5)

(fstr name " owes " (:fmt "N2" total))
;=> "Ann owes 1,234.50"
(fstr "cart: " (:each (item (list "tea" "jam") :sep ", ") item))
;=> "cart: tea, jam"
(fstr "3 file" (:when (> 3 1) "s"))
;=> "3 files"
```

| Directive | Gives |
| --- | --- |
| `(:fmt "N2" x)` | `x` with a .NET format string |
| `(:pr x)` | `x` as it would be written |
| `(:left 8 part...)` | the parts, padded to 8 characters; also `:right` and `:center` |
| `(:when test part...)` | the parts, if the test is true |
| `(:if test then else)` | one part or the other |
| `(:each (x coll) part...)` | the parts for each item; `(x coll :sep ", ")` puts something between them |
| `(:lines part...)` | the parts, each on its own line |

Columns come from nesting them:

```lisp
(define stock (list (list "tea" 4) (list "coffee" 12)))

(System.Console:WriteLine
  (fstr (:each (row stock :sep "\n")
          (:left 8 (first row)) (:right 3 (second row)))))
;out> tea       4
;out> coffee   12
```

## format

`format` is .NET's `String.Format`, with the invariant culture: `{0}` is the first argument, `{1,8:N2}` the second,
padded to 8 characters with two places. To use another culture, put it first, as with `String.Format`.

```lisp
(format "{0} owes {1:N2}" "Ann" 1234.5)
;=> "Ann owes 1,234.50"
(format "{0,-6}|{1,6:N2}|" "tea" 2.5)
;=> "tea   |  2.50|"
(format (System.Globalization.CultureInfo:GetCultureInfo "de-DE") "{0:N2}" 1234.5)
;=> "1.234,50"
```

## $

`$` is `format` with expressions in the braces instead of numbers, as `$"..."` is in C#. What follows an expression, a
width or a .NET format string, means what it does for `format`, and `{{` is a brace.

```lisp
(define who "Ann")
($ "Hello {who}")
;=> "Hello Ann"
($ "{who} has {(+ 1 2)} new")
;=> "Ann has 3 new"
($ "{(str who \"!\")}")
;=> "Ann!"
```

Names can be bound before the template, each able to use the ones before it.

```lisp
($ (name "Ann") (total 1234.5) "{name} owes {total,10:N2}|")
;=> "Ann owes   1,234.50|"
```

The culture is the invariant one unless `:culture` gives another.

```lisp
($ (total 1234.5) :culture (System.Globalization.CultureInfo:GetCultureInfo "de-DE") "{total:N2}")
;=> "1.234,50"
```

A colon or a comma after a name starts a format or a width, so put a static member in a form of its own, as
`{(do System.Math:PI):N2}`. The template is an ordinary string, so quotes inside it are escaped, and it has to be
written where `$` is, since it is read when the code is expanded. The bindings can be used by the `:culture`
expression too.

In the template of a macro, the names in a `$` string are looked up where the macro is used, and `x#` names are not
renamed. Use `str` or `format` there.

## cj-format

`cj-format` works like Clojure's `format`, with the `%` directives of Java: `%s`, `%d`, `%f`, `%e`, `%x`, `%X`, `%o`,
`%b` (true or false), `%c`, `%n` and `%%`. Flags `-`, `0`, `+` and `,` work, as do a width and a precision. `printf`
writes the result.

```lisp
(cj-format "%-6s|%6.2f|" "tea" 2.5)
;=> "tea   |  2.50|"
(cj-format "%,d items, id %05d" 12000 42)
;=> "12,000 items, id 00042"
```

## cl-format

`cl-format` takes Common Lisp's `~` directives, and as in Clojure its first argument says where the text goes: `nil`
to get it back, or `true` to write it.

```lisp
(cl-format nil "~a has ~d file~:p" "Ann" 3)
;=> "Ann has 3 files"
(cl-format nil "~{~a~^, ~}" (list 1 2 3))
;=> "1, 2, 3"
(cl-format nil "~[no~;one~:;many~] ~:[closed~;open~]" 5 true)
;=> "many open"
```

| Directive | Gives |
| --- | --- |
| `~a` `~s` | a value, as shown or as written; `~10a` pads it, `~10@a` on the left |
| `~d` `~x` `~o` `~b` | a whole number; `~:d` adds commas, `~@d` a sign, `~5,'0d` pads with zeros |
| `~,2f` `~$` | a number to so many places |
| `~%` `~~` | a new line, a `~` |
| `~p` `~:p` `~@p` | a plural ending, `:` for the argument just used, `@` for `y` or `ies` |
| `~{...~}` | the clause for each item of a list; `~:{` takes a list of lists, `~^` stops at the end |
| `~[...~;...~]` | the clause picked by a number; `~:[` by true or false, `~@[` only if there is a value |
| `~(...~)` | lower case; `~:(` capitalises words, `~@(` the first, `~:@(` upper case |

Numbers are written the same way whatever the culture of the machine.
