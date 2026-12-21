# Parinfer

[Parinfer](https://shaunlebron.github.io/parinfer/) keeps the brackets of your code in step with its indentation, so
that you write the indentation, which you can see, and the brackets follow. It is on by default in the
[REPL](repl.md), in the editable examples on these pages and in the terminal REPL, and it is there for your own code
as the functions below.

Lispish runs a port of the [Parinfer library](https://github.com/parinfer/parinfer.js), with brackets `(`, `{`, `#{`
and `#(`, `;` comments, `#| |#` block comments and `#\x` characters. It is the same code in the page, in the terminal and
in the functions.

## The modes

Which of the brackets and the indentation is taken as the truth is the mode:

- **Indent Mode** takes the indentation. The closing brackets at the end of a line are worked out from how the lines
  that follow are indented, and the ones that you wrote there are not kept. This is what you want while typing.
- **Paren Mode** takes the brackets. The lines are indented to agree with them, and brackets that do not match are an
  error. This is what you want for code written without Parinfer.
- **Smart Mode** is Indent Mode that also knows what your edit was. When you indent or dedent a line, the code inside
  it moves too, and a line that you dedent closes the form before it, as in the page. It needs the text as it was
  before the edit. When it cannot tell what to keep, it falls back on Paren Mode.

## In the editors

In the page, the box under the input of the [REPL](repl.md) turns Parinfer on and off, and the page remembers. In the
terminal, `LISPISH_PARINFER=off` turns it off. See the REPL page for the keys.

- In the page, the closing brackets appear after the cursor as you type, and a new line starts indented where the
  form that you are in has its body.
- In the terminal, the input is edited over as many lines as it takes: **Up** and **Down** move between its lines,
  and **Alt+Enter** or **Ctrl+J** starts an indented line wherever the cursor is.

## From Lispish

`parinfer-indent` gives the text with the closing brackets that its indentation calls for.

```lisp
(print (parinfer-indent "(define (double x)\n  (* x 2"))
;out> (define (double x)
;out>   (* x 2))
```

An indentation that closes a form closes it, whatever you wrote at the end of the lines before:

```lisp
(print (parinfer-indent "(define (a)\n  (b)))\n(c)"))
;out> (define (a)
;out>   (b))
;out> (c)
```

`parinfer-paren` is the other way: the brackets are as they are and the lines are moved to agree with them.

```lisp
(print (parinfer-paren "(define (double x)\n(* x 2))"))
;out> (define (double x)
;out>  (* x 2))
```

Brackets that do not match are an error that names what is wrong and where:

```lisp
(parinfer-paren "(a))")
;error> parinfer-paren: unmatched-close-paren (line 1, column 4)
```

`parinfer-smart` takes the text as it was and the text with the edit made, and so can tell that the line was
indented, and move the code inside it:

```lisp
(print (parinfer-smart "(a\n  b\n  c)" "(a\n    b\n  c)"))
;out> (a
;out>     b
;out>   c)
```

### The cursor

Each of the three takes `:cursor`, the position in the text (counting characters from 0) that the cursor is at.
Given one, they give a list of the text and where the cursor is in it, which moves when the text before it does. For
`parinfer-smart`, `:previous-cursor` says where the cursor was before the edit.

```lisp
(parinfer-indent "(a (b" :cursor 5)
;=> ("(a (b))" 5)
```

### The indentation of a new line

`parinfer-next-indent` gives the spaces that a new line at a position starts with: those of the body of the form that
the position is in. It is an empty string in a string that is not finished.

```lisp
(parinfer-next-indent "(define (f x)" 13)
;=> "  "
(parinfer-next-indent "(a (b c" 7)
;=> "     "
```

Text that is not a string is an error, as is a position that is not a number from 0 up.

### Using it for your own tools

The functions take and give strings, so that they can be part of what you write for code that other code writes. For
example, to take code written without thought of its brackets and bring them into line, then lay it out:

```lisp
(print (format-code (parinfer-indent "(define (area r)\n  (* 3 (* r r")))
;out> (define (area r)
;out>   (* 3 (* r r)))
```
