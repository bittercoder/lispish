# String interpolation

`$` builds a string from a template with expressions in braces, like `$"..."` in C#.

```lisp
(def who "Ann")
($ "Hello {who}")
;=> "Hello Ann"
($ "{who} has {(+ 1 2)} new")
;=> "Ann has 3 new"
```

A width and a .NET format string follow the expression, as in [`format`](format.md#format), which also decides how
values are shown. Write `{{` or `}}` for a brace.

## Bindings and culture

You can bind names before the template, in a vector of names and values. Each one can use the names before it.

```lisp
($ [name "Ann" total 1234.5] "{name} owes {total,10:N2}|")
;=> "Ann owes   1,234.50|"
```

`$` uses the invariant culture unless you pass `:culture`. The expression after it can use the bindings.

```lisp
($ [total 1234.5] :culture (System.Globalization.CultureInfo:GetCultureInfo "de-DE") "{total:N2}")
;=> "1.234,50"
```

## Limits

The template has to be written out inside the `$` form. Passing a variable that holds a string is an error, because the
template is read when the code is expanded. It's an ordinary string, so escape any quotes inside it.

A colon or comma after a name starts a format or width. To use a static member such as `System.Math:PI`, put it in
parentheses or write it with a dot.

```lisp
($ "{(do System.Math:PI):N2}")
;=> "3.14"
($ "{System.Math.PI:N2}")
;=> "3.14"
```

In a [macro's template](templates.md), names inside a `$` string are looked up where the macro is used, and `x#` names
aren't renamed. Use `str` or `format` there.
