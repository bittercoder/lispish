# Values and literals

# Values and literals

A program is made of expressions, and each gives a value. Numbers, strings, characters, keywords, `true`, `false`,
`nil` and the empty list evaluate to themselves. A symbol gives what it is bound to, and any other list is a call.

```lisp
42
;=> 42
"text"
;=> "text"
(+ 1 (* 2 3))
;=> 7
```

Values are shown as you would write them, so strings have their quotes. Printing a string writes only its characters.

Each kind has a page: [numbers](numbers.md), [strings and characters](characters.md), [true, false and nil](truth.md), [keywords and symbols](keywords.md) and [lists](lists.md).

## Comments

`;` starts a comment that runs to the end of the line. `#|` and `|#` surround a block comment, and these can be
nested.

```lisp
#| Not evaluated, #| not even this |# |#
(+ 1 2) ; three
;=> 3
```
