# String interpolation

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
