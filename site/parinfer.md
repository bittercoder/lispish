# Parinfer

[Parinfer](https://shaunlebron.github.io/parinfer/) keeps the brackets of your code in step with its indentation. You
indent the code and it writes the closing brackets.

```lisp
(print (parinfer-indent "(define (double x)\n  (* x 2"))
;out> (define (double x)
;out>   (* x 2))
```

Lispish runs a port of the [Parinfer library](https://github.com/parinfer/parinfer.js). It knows the brackets `(`,
`[`, `{`, `#{` and `#(`, `;` comments, `#| |#` block comments, and characters such as `\(` or `#\(`. The page, the terminal and the
functions below all use the same code.

## The modes

A mode decides whether the brackets or the indentation wins.

- **Indent Mode** follows the indentation. It works out the closing brackets at the end of each line and drops the
  ones you wrote there. Use it while typing.
- **Paren Mode** follows the brackets. It indents the lines to match, and brackets that don't match are an error. Use
  it on code written without Parinfer.
- **Smart Mode** is Indent Mode that also knows what you edited. When you indent or dedent a line, the code inside it
  moves too. It needs the text from before the edit, and sometimes falls back on Paren Mode.

## While you type

Parinfer is on by default in the editable examples on these pages, in the [REPL page](repl.md) and in the terminal
REPL. The VS Code extension and the language server don't have it.

In the page, the box under the REPL's input turns it on and off, and the page remembers your choice. The closing
brackets appear after the cursor, and a new line starts indented to the body of the form you're in.

In the terminal, set `LISPISH_PARINFER=off` to turn it off. **Up** and **Down** move between the lines of your input,
and **Alt+Enter** or **Ctrl+J** starts an indented line anywhere in it. The [REPL page](repl.md) lists the keys.

## From Lispish

`parinfer-indent` applies Indent Mode. An indentation that closes a form closes it, whatever brackets you wrote on the
lines before:

```lisp
(print (parinfer-indent "(define (a)\n  (b)))\n(c)"))
;out> (define (a)
;out>   (b))
;out> (c)
```

`parinfer-paren` applies Paren Mode. It moves the lines to agree with the brackets:

```lisp
(print (parinfer-paren "(define (double x)\n(* x 2))"))
;out> (define (double x)
;out>  (* x 2))
```

It reports brackets that don't match, and where they are:

```lisp
(parinfer-paren "(a))")
;error> parinfer-paren: unmatched-close-paren (line 1, column 4)
```

`parinfer-smart` takes the text before your edit and the text after it. Here `b` was indented, and `c` moves with it
because it's inside the same form:

```lisp
(print (parinfer-smart "(a\n  b\n  c)" "(a\n    b\n  c)"))
;out> (a
;out>     b
;out>   c)
```

### The cursor

All three take `:cursor`, the position of the cursor counted in characters from 0. They then return a list of the text
and the new position of the cursor. `parinfer-smart` also takes `:previous-cursor`, where the cursor was before the
edit.

```lisp
(parinfer-indent "(a (b" :cursor 5)
;=> ("(a (b))" 5)
```

### Indenting a new line

`parinfer-next-indent` returns the spaces that a new line at a position starts with. It returns an empty string inside
an unfinished string or block comment.

```lisp
(parinfer-next-indent "(define (f x)" 13)
;=> "  "
(parinfer-next-indent "(a (b c" 7)
;=> "     "
```

You can combine these with [`format-code`](formatter.md) to clean up code that another program wrote:

```lisp
(print (format-code (parinfer-indent "(define (area r)\n  (* 3 (* r r")))
;out> (define (area r)
;out>   (* 3 (* r r)))
```
