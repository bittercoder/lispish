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

Errors like this one add a hint where they can: a name that is spelt much the same, the module to `require`, what a
function takes when it was given too few or too many arguments, or the members a .NET type does have.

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

The exception's message is one line, ending in the line and column. That is what `;error>` checks here and what a
`catch` sees.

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

An error raised inside functions also lists where they were called from, innermost first:

```text
Called from:

    input:2:27, calling price
    input:3:1, calling total
```

The list is partial. A call in [tail position](recursion.md) takes the place of the function that
made it, so it leaves no line.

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
