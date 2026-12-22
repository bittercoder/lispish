# Values and literals

A program is made of expressions. Each expression returns a value.

Numbers, strings, characters, keywords, `true`, `false`, `nil` and the empty list evaluate to themselves. A symbol
evaluates to the value it's bound to. Any other list is a call, or a special form such as `if`.

A vector `#(...)`, a map `{...}` or a set `#{...}` evaluates what it holds. The result is a new vector, map or set.

```lisp
42
;=> 42
"text"
;=> "text"
(+ 1 (* 2 3))
;=> 7
```

Values are printed the way you'd write them, so a string keeps its quotes. When you print a string with `println`,
only its characters are written.

Each kind of value has its own page: [numbers](numbers.md), [strings and characters](characters.md),
[true, false and nil](truth.md), [keywords and symbols](keywords.md), [lists](lists.md) and
[vectors, maps and sets](collections.md).

## Comments

`;` starts a comment that runs to the end of the line. A block comment goes between `#|` and `|#`, and block comments
can be nested.

```lisp
#| Not evaluated, #| not even this |# |#
(+ 1 2) ; three
;=> 3
```


