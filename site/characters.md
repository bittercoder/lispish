# Strings and characters

Strings are .NET strings, so their methods and properties work on them.

```lisp
(.Length "lispish")
;=> 7
(.ToUpper "lispish")
;=> "LISPISH"
(System.String:Concat "Total: " 42)
;=> "Total: 42"
```

The escapes in a string are `\\`, `\"`, `\n`, `\r`, `\t`, `\uXXXX` and `\u{X...}`. Any other escape is an error.

```lisp
(System.Console:WriteLine "one\ntwo")
;out> one
;out> two
```

## Characters

A character is written with `\`, as in `\a`, or with `#\`, which is how Lispish prints it. You can write it as itself, by name, or by its code in hex: `#\x41` or `#\u03BB`.
The names are `\space`, `\newline`, `\tab`, `\return` and `\nul`.

```lisp
#\a
;=> #\a
#\x41
;=> #\A
#\u03BB
;=> #\λ
```

A character is a whole Unicode code point, so an emoji is one character. A .NET method is given a `char` for a code up
to `FFFF`, and a `System.Text.Rune` for a higher one.

A string's length counts UTF-16 units, as in C#. A string isn't a list, so `first` doesn't take one. Call
`.ToCharArray` to get its characters.

```lisp
(.Length "😀")
;=> 2
(first "abc")
;error> a String
```

To build strings from values, see [building strings](strings.md).
