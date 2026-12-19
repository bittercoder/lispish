# Error messages

An error that nothing catches stops what is running. It says what went wrong and shows the source, with the
expression that failed underlined:

```text
error: Unbound symbol
  ┌─ input:2:4
  │
2 │ (+ totl 1)
  │    ^^^^ nothing is named totl

Did you mean total?
```

The script runner, the REPL, the examples on this site and `lispish-web` all show errors this way. `lispish-web` also
writes an error raised by an endpoint to standard error. Where there is colour, the frame, the title and the
underlines are told apart, and the code is highlighted. A terminal gets colour unless `NO_COLOR` is set or the output
is redirected. To show errors in a program of your own, see [Embedding Lispish](embedding.md).

The line after `┌─` gives the file, line and column. Text that was not read from a file, such as a REPL entry, is
called `input`. Only the latest 500 such texts are kept, so an error in a function from an older one gives its line
and column with no source.

An expression that runs over several lines is bracketed in the margin, and the middle of a long one is left out:

```text
error: Division by zero
  ┌─ input:1:1
  │
1 │ ╭ (apply / (list 1
2 │ │    0))
  │ ╰──────^
```

In the source shown, tabs are expanded to four columns, wide characters and emoji take two, and very long lines are
cut down to the part around the error. The column in the header counts UTF-16 code units.

## Hints

Some errors say more, to help put them right:

| Error | What is added |
| --- | --- |
| Unbound symbol | names that are spelt much the same; the module to `require`; a record's fields |
| A name a module does not export | the names it does export |
| Wrong number of arguments | what the function, macro or record takes, and where it was defined |
| Not a function | what the value is, and how to write a list |
| No method | the types there are methods for, or how to add one |
| Unknown .NET type or member | the full name of the type, or members there are |
| No .NET method takes the arguments | what the methods can be given |

```lisp
(define (add a b) (+ a b))
(add 1)
;error> The function add takes 2 argument(s) but was given 1
```

```text
error: Wrong number of arguments
  ┌─ input:2:1
  │
1 │ (define (add a b) (+ a b))
  │         --------- add is defined here
2 │ (add 1)
  │ ^^^^^^^ 1 argument given

The function add takes 2 arguments:

    (add a b)
```

## Wrong arguments

When a function is given the wrong type of value, the argument is underlined, and the error says what was expected
and what was given:

```text
error: Type mismatch
  ┌─ input:2:8
  │
2 │ (+ 100 name)
  │        ^^^^ this is a String

The + function expects arguments of this type:

    Number

But this argument has this value:

    "Ada"
```

Some calls have no expression for the argument, as with `apply`, a function passed to `map`, or a function that calls
the built-in itself, such as `second`. The whole call is underlined then, and the value is shown.

This covers arithmetic, numeric conversions, comparisons, the list and sequence functions, record accessors,
`satisfies?`, and the items of `mutable-dict` and `mutable-set`. A nil or repeated key of a `mutable-dict` is underlined in the same way,
and so is a zero that `/` was given to divide by.

## What code sees

Showing an error does not change the exception. Its `.Message` is one line, ending in the line and column, and
`.Detail` leaves that off. The message is what `;error>` checks here and what a `catch` sees. It stays short, such as
`+: not a number: "a"`, however much the error shows. Its line and column are those of the underlined argument, except
for a division by zero, where they are those of the call.

```lisp
(define (add-one x) (+ x 1))
(add-one "a")
;error> +: not a number: "a"
```

```lisp
(.Substring "abc" 5)
;error> .Substring failed
```

The message of a .NET exception comes from .NET, and .NET chooses its wording.

## Called from

An error raised inside functions also lists the calls that were waiting for a result, innermost first:

```text
Called from:

    input:2:27, calling price
    input:3:1, calling total
```

This is not a full stack trace. A call in [tail position](recursion.md) takes the place of the function that made it,
so it leaves no line. Nor are calls listed that are made inside Lispish's own library or by .NET code, or one that the
error is already shown at. A call that repeats, as in recursion, is listed once with how many times. A long list keeps
the eight innermost and two outermost lines and says how many calls are left out between them.

An error that is thrown or awaited again starts a list of its own. A `catch` clause that throws what it caught keeps
the calls made up to there.

## Text that does not parse

Text that does not parse is shown the same way. A list that is never closed is marked at its `(`, and the
indentation is used to suggest where the `)` was meant to go:

```text
error: Parse error
  ┌─ input:1:1
  │
1 │ (define (f x)
  │ ^ Unterminated list, missing ')'
2 │   (+ x 1)
  │          - a ) is probably missing here

Line 4 is indented as if the list opened on line 1 had been closed.
```

Where the indentation says nothing, the suggestion is the end of the text. It is a guess, and only the parser's own
message is certain.

Other parse errors are helped in the same way:

| Error | What is added |
| --- | --- |
| Unexpected `)` | the form that was already complete, or the `)` that the indentation says is one too many |
| Unterminated string | an earlier string that runs over lines, whose closing quote may be missing; a final `\"` |
| Unterminated block comment | that block comments nest |
| A bad literal or escape | the whole token underlined, and what can be written instead |

[`(fmt)`](repl.md) in the REPL shows these too, as does the [`lispish fmt`](formatter.md) command. A file read by `load` or `require`
has them, with the message `Parse error in <path>: ...`.
