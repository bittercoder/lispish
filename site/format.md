# format, cj-format and cl-format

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
