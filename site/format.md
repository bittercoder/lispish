# format, cj-format and cl-format

These three build a string from a control string and arguments. `format` uses .NET's syntax, `cj-format` uses
Clojure's and `cl-format` uses Common Lisp's.

## format

`format` is .NET's `String.Format`. `{0}` is the first argument, and `{1,8:N2}` is the second with two decimal places,
padded to 8 characters.

```lisp
(format "{0} owes {1:N2}" "Ann" 1234.5)
;=> "Ann owes 1,234.50"
(format "{0,-6}|{1,6:N2}|" "tea" 2.5)
;=> "tea   |  2.50|"
```

It uses the invariant culture. To use another one, pass it first.

```lisp
(format (System.Globalization.CultureInfo:GetCultureInfo "de-DE") "{0:N2}" 1234.5)
;=> "1.234,50"
```

Values are shown as .NET shows them, so a boolean is `True` and your [`to-str`](strings.md#your-own-types) methods
aren't called. Pass `(str x)` to get what `str` shows. `nil` shows as nothing.

A `Double` differs too. `format` and `$` show `6.0` as `6`, as .NET does. `str` shows `6.0`.

```lisp
(format "{0} {1}|{2}|" true (str true) nil)
;=> "True true||"
```

If `nil` or `true` comes first, `format` works as `cl-format`.

## cj-format

`cj-format` works like Clojure's `format`, with the `%` directives of Java. `printf` writes the result to the console.

```lisp
(cj-format "%-6s|%6.2f|" "tea" 2.5)
;=> "tea   |  2.50|"
(cj-format "%,d items, id %05d" 12000 42)
;=> "12,000 items, id 00042"
```

The directives are `%s`, `%S` (upper case), `%d`, `%f`, `%e`, `%x`, `%X`, `%o`, `%b` (`true` or `false`), `%c`, `%n`
and `%%`. You can use the flags `-`, `0`, `+` and `,`, a width and a precision.

An unknown directive, a missing argument or the wrong type of number throws an error. Extra arguments are ignored. As in
Java, `%x` and `%o` show a negative number that fits a `long` in two's complement.

## cl-format

`cl-format` takes Common Lisp's `~` directives. As in Clojure, its first argument is `nil` to return the text or `true`
to write it.

```lisp
(cl-format nil "~a has ~d file~:p" "Ann" 3)
;=> "Ann has 3 files"
(cl-format nil "~{~a~^, ~}" (list 1 2 3))
;=> "1, 2, 3"
(cl-format nil "~[no~;one~:;many~] ~:[closed~;open~]" 5 true)
;=> "many open"
```

| Directive | Writes |
| --- | --- |
| `~a` `~s` | a value, as `str` or `pr-str` shows it; `~10a` pads on the right, `~10@a` on the left |
| `~d` `~x` `~o` `~b` | a whole number; `~@d` adds a sign, `~5,'0d` pads with zeros |
| `~:d` `~:x` `~:o` `~:b` | the same with a comma every three digits |
| `~,2f` `~$` | a number to that many places; `~$` always uses 2 |
| `~%` `~~` | a new line, a `~` |
| `~p` `~:p` `~@p` | a plural ending; `:` reuses the last argument, `@` writes `y` or `ies` |
| `~{...~}` | the clause for each item of a list; `~:{` takes a list of lists, `~^` stops after the last item |
| `~[...~;...~]` | the clause picked by a number; `~:[` by true or false, `~@[` only if there's a value |
| `~(...~)` | lower case; `~:(` capitalises words, `~@(` the first letter, `~:@(` everything |

Numbers are written the same way whatever the culture of the machine.
