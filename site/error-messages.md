# Error messages

An error that nothing catches stops what's running. The message says what went wrong and underlines the expression that
failed.

```text
error: Unbound symbol
  ┌─ input:2:4
  │
2 │ (+ totl 1)
  │    ^^^^ nothing is named totl

Did you mean total?

    (+ total 1)
```

The script runner, the REPL, the examples on this site and `lispish-web` show errors this way. `lispish-web` writes an
error thrown by an endpoint to standard error. A terminal gets colour unless `NO_COLOR` is set or the output is
redirected. To show errors in your own program, see [embedding Lispish](embedding.md).

## Reading a message

The line after `┌─` gives the file, line and column. The column counts UTF-16 code units. Text that wasn't read from a
file, such as a REPL entry, is called `input`.

Only the latest 500 such texts are kept, and at most 4 million characters in all. An error in a function from an older
one gives its line and column with no source.

An expression over several lines is bracketed in the margin. The middle of a long one is left out.

```text
error: Division by zero
  ┌─ input:1:1
  │
1 │ ╭ (apply / (list 1
2 │ │    0))
  │ ╰──────^
```

The source shows tabs as four columns, and wide characters and emoji as two. A very long line is cut down to the part
around the error.

Errors raised inside functions also list the waiting calls, innermost first.

```text
Called from:

    input:2:27, calling price
    input:3:1, calling total
```

This isn't a full stack trace. A call in [tail position](recursion.md) replaces the function that made it, so it leaves
no line. Calls made inside Lispish's own library or by .NET code aren't listed.

Recursion is listed once, with the number of calls. A long list keeps the eight innermost and two outermost lines. A
`catch` clause that throws what it caught keeps the calls made so far. An exception you save and throw later starts a
new list.

## Hints and arguments

Some errors add a hint:

| Error | What's added |
| --- | --- |
| Unbound symbol | similar names, the module to `require`, or a record's fields |
| A name from another language, such as `defun` or `True` | what to write in Lispish |
| `catch` without a type, or a pattern that names no type | what goes there, or a record with a similar name |
| A name a module doesn't export | the names it does export |
| Wrong number of arguments | what the function, macro or record takes, and where it was defined |
| Not a function | what the value is, and how to write a list |
| No method | the types there are methods for, or how to add one |
| Unknown .NET type or member | the full type name, or the members there are |
| No .NET method takes the arguments | what the methods can be given |

```lisp
(def double (func [x] (* x 2)))
;error> nothing is named func
```

```lisp
(defn add [(a :type Number) (b :type Number)] (+ a b))
(add 1)
;error> The function add takes 2 argument(s) but was given 1
```

When a built-in function gets the wrong type of value, the argument is underlined.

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

Sometimes there's no expression for the argument, as with `apply`, a function passed to `map`, or `second`, which calls
another built-in. The whole call is underlined then, and the value is shown.

This covers arithmetic, conversions, comparisons, the list and sequence functions, record readers and `satisfies?`. It
also covers the items of `mutable-set` and `mutable-dict`, including a nil or repeated key, and a zero you divide by.

A comparison of two kinds, such as `(= 0 "x")`, underlines both values, as neither is wrong on its own.

For your own functions and macros, see [raising your own errors](raising-errors.md).

## Fixes

Some errors propose a **fix**: the line of your code, written the way it was probably meant.

```text
error: let takes names and values in one vector
  ┌─ input:1:7
  │
1 │ (let [(x 1)] x)
  │       ^^^^^ this name and value are in a list of their own

Write the names and values one after another. Did you mean:

    (let [x 1] x)
```

Nothing changes your code unless you ask. In the REPL, `(fix)` makes the change and runs the code from the form that
failed. A function that you defined earlier is defined again. In the browser, press **Apply fix**. The [editor](editor-features.md) offers quick fixes, and [`--errors=json`](errors-as-json.md) lists
fixes as edits.

Fixes are proposed for:

- misspelt names, members, types, keywords, exports, options and frame columns
- a name that another loaded module exports
- the names of parameters or parts written before their values
- `let` and `cond` written with a list around each pair
- a bracket, quote or block comment that doesn't balance

An error with no clear fix says what was expected instead. Your own errors [can offer fixes](raising-errors.md) too. A
program that hosts Lispish [reads them as data](embedding-errors.md#your-own-errors).

## What code sees

The drawing is only for display. An error from Lispish has a one-line `.Message` that ends in the line and column, and a
`.Detail` without them.

```lisp
(language :types :loose)   ; the message below is the one that + gives
(defn add-one [x] (+ x 1))
(add-one "a")
;error> +: expected a Number, but was given "a", a String
```

The position is the underlined argument's, except for a division by zero, which has the call's. When a .NET method throws, the printed message names the method. A `catch`
gets [.NET's exception](errors.md#what-you-catch), with .NET's own wording.

```lisp
(.Substring "abc" 5)
;error> .Substring failed
```

## Text that doesn't parse

A list that's never closed is marked at its `(`. The indentation is used to guess where the `)` was meant to go.
A vector, map or set that's never closed is treated the same way.

```text
error: Parse error
  ┌─ input:1:1
  │
1 │ (defn f [x]
  │ ^ Unterminated list, missing ')'
2 │   (+ x 1)
  │          - a ) is probably missing here

Line 3 is indented as if the list opened on line 1 had been closed.

    (defn f [x]
      (+ x 1))
```

If the indentation gives no clue, the suggestion is the end of the text. Other parse errors are helped too:

| Error | What's added |
| --- | --- |
| Unexpected `)`, `]` or `}` | the form that was already complete, or the bracket that the indentation says is one too many |
| A bracket closed by the wrong kind, as in `[a b)` | the opening bracket, and the one that closes it |
| Unterminated string | an earlier string over several lines whose closing quote may be missing |
| Unterminated block comment | that block comments nest |
| A bad literal or escape | the whole token underlined, and what you can write instead |

[`(fmt)`](repl.md) in the REPL and [`lispish fmt`](formatter.md) show parse errors this way. For a file read by `load`
or `require`, the message starts `Parse error in <path>:`.
