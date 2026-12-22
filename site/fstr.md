# fstr: strings from forms

`fstr` is `str` with *directives*, which are lists that start with a keyword. They add formatting, padding, conditions
and loops. They're ordinary forms rather than syntax inside a string, so you can nest them.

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

| Directive | Returns |
| --- | --- |
| `(:fmt "N2" x)` | `x` with a .NET format string, in the invariant culture |
| `(:pr x)` | `x` as `pr-str` writes it |
| `(:left 8 part...)` | the parts, padded to 8 characters; also `:right` and `:center` |
| `(:when test part...)` | the parts, if the test is true |
| `(:if test then else)` | one part or the other |
| `(:each (x coll) part...)` | the parts for each item; `(x coll :sep ", ")` puts something between items |
| `(:lines part...)` | the parts, each on its own line |

Anything else is shown as `str` shows it. A list that starts with any other keyword throws `fstr: unknown directive`.

## Columns

Nest directives to line up columns.

```lisp
(define stock (list (list "tea" 4) (list "coffee" 12)))

(System.Console:WriteLine
  (fstr (:each (row stock :sep "\n")
          (:left 8 (first row)) (:right 3 (second row)))))
;out> tea       4
;out> coffee   12
```
