# Strings and characters

Strings are .NET strings, so their methods and properties work on them. The escapes are `\\`, `\"`, `\n`, `\r`,
`\t`, `\uXXXX` and `\u{X...}`.

```lisp
(.Length "lispish")
;=> 7
(.ToUpper "lispish")
;=> "LISPISH"
(System.String:Concat "Total: " 42)
;=> "Total: 42"
(System.Console:WriteLine "one\ntwo")
;out> one
;out> two
```

A character is written with `#\`. Some have names: `#\space`, `#\newline`, `#\tab`, `#\return` and `#\nul`. Any can be
given by its code, as in `#\x41`, or by four hex digits, as in `#\u03BB`. A character is a whole Unicode code point, so an emoji is one character.

```lisp
#\a
;=> #\a
#\x41
;=> #\A
#\u03BB
;=> #\λ
```

To build strings from values, see [interpolation](interpolation.md).
