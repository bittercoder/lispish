# Error messages

## What they look like

An error that nothing catches is shown with a title, the file, line and column, and the source with the expression that
failed underlined.

```text
error: Unbound symbol
  ┌─ c.lsp:2:4
  │
2 │ (+ totl 1)
  │    ^^^^ nothing is named totl

Did you mean total?
```

An expression that runs over several lines is bracketed in the margin, and the middle of a long one is left out.

```text
error: Division by zero
  ┌─ input:1:1
  │
1 │ ╭ (apply / (list 1
2 │ │    0))
  │ ╰──────^
```

The script runner, the REPL, the web playground and `lispish-web` all show errors this way. Where there is colour, the frame, the
title and the underlines are told apart, and the code is highlighted as it is in the editor, names included. `lispish-web` also writes an
error raised by an endpoint to standard error. The terminal uses colour unless `NO_COLOR` is set or the output is
redirected.

Text that was not read from a file, such as a REPL entry, is called `input`. Only the latest 500 such texts are kept. An
error in a function from an older one gives its line and column with no source, never the source of something else.

Columns in the header count UTF-16 code units. In the source shown, tabs are expanded to four columns, wide characters
and emoji take two, and very long lines are cut down to the part around the error.

## Wrong arguments

When a function is given the wrong type of value, the argument is underlined, where it was written in the call:

```text
error: Type mismatch
  ┌─ a.lsp:4:10
  │
4 │   (+ 100 x))
  │          ^ this is an Order

The + function expects arguments of this type:

    Number

But this argument has this value:

    #<Order :id 1 :total 2>
```

Some calls have no expression for the argument, as with `apply`, a function passed to `map`, or a function that calls
the built-in itself, such as `second`. The whole call is underlined then, and the value is shown.

This covers arithmetic, numeric conversions, comparisons, the list and sequence functions, record accessors,
`satisfies?`, and the items of `mutable-dict` and `mutable-set`. The message is still the short one, such as
`+: not a number: #<Order :id 1 :total 2>`, and its line and column are those of the argument.

A nil or repeated key of a `mutable-dict` is underlined in the same way, and so is a zero that `/` was given to divide by.
The line and column of a division by zero's message are still those of the call.

## Hints

Some errors say more, to help put them right:

| Error | What is added |
| --- | --- |
| Unbound symbol | names that are spelt like it; the module to `require`; a record's fields |
| A name a module does not export | the names it does export |
| Wrong number of arguments | what the function, macro or record takes, and where it was defined |
| Not a function | what the value is, and how to write a list |
| No method | the types there are methods for, or how to add one |
| Unknown .NET type or member | the full name of the type, or members there are |
| No .NET method takes the arguments | what the methods can be given |

```text
error: Wrong number of arguments
  ┌─ input:3:1
  │
1 │ (define (add a b)
  │         --------- add is defined here
  ⋮
3 │ (add 1)
  │ ^^^^^^^ 1 argument given

The function add takes 2 arguments:

    (add a b)
```

Hints are worked out only when an error is shown, so code that catches errors pays nothing for them.

## Called from

An error raised inside functions ends with the calls that were waiting for a result, innermost first:

```text
error: Type mismatch
  ┌─ u.lsp:1:27
  │
1 │ (define (price item) (* 2 item))
  │                           ^^^^ this is a String

The * function expects arguments of this type:

    Number

But this argument has this value:

    "a"

Called from:

    u.lsp:2:27, calling price
    u.lsp:3:1, calling total
```

This is not a full stack trace. A call in tail position takes the place of the function that made it, so it leaves no
line; calls made inside `core.lsp` or by C# code are not listed either, and nor is a call that the error is already
shown at. A call that repeats, as in recursion, is listed once with how many times. A long list keeps the eight
innermost and two outermost lines and says how many calls are left out between them.

An error that is thrown or awaited again starts a list of its own. A `catch` clause that throws what it caught keeps the
calls made up to there.

The lines are collected only while an error is on its way out, so calls that succeed pay nothing for them.

## Text that does not parse

A list that is never closed is shown at its opening `(`. Lispish then reads the indentation to suggest where the `)`
belongs: a line that starts no further in than an open `(` was not meant to be inside it.

```text
error: Parse error
  ┌─ b.lsp:1:1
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

`lispish fmt` and the REPL's `(fmt)` show these too. A file read by `load` or `require` has them, with the message
`Parse error in <path>: ...`. All of this is worked out from the source only when an error is shown. A `ParseException`
from `Parser.Parse` or `Parser.ParseAll` has no source kept, so it gives the line and column alone.

## Raising your own

A library can report a bad argument the way the built-ins do. `check-arg` names a requirement of a parameter: the
parameter, the test it has to pass, and what was expected.

```lisp
(module bank (export withdraw))

(define (withdraw balance amount)
  (check-arg amount (> amount 0) "a positive number")
  (- balance amount))
```

A caller's mistake is underlined in the caller's file, not in the module:

```text
error: Bad argument
  ┌─ main.lsp:2:20
  │
2 │ (bank/withdraw 100 (- 0 5))
  │                    ^^^^^^^ this is an Integer

The withdraw function expects this argument to be:

    a positive number

But this argument has this value:

    -5
```

The message is `withdraw: expected a positive number, got -5`, followed by the file, line and column of the argument.

`check-arg` is a macro over `(raise-error message option...)`, which raises an error whenever it is reached. The message
may be `nil`, to have one made from the options. `check-arg` takes the same options after what was expected.

| Option | What it does |
| --- | --- |
| `:title text` | the first line. It is `Bad argument` when a parameter is blamed or something was expected, else the message |
| `:blame parameter` | underlines what the caller wrote for this parameter of a function around the code |
| `:expected text` | what was expected |
| `:actual value` | what was found instead; a blamed parameter's value if not given |
| `:label text` | what to write under the underline; `this is a String`, and so on, if not given |
| `:hint text` | a paragraph at the end |
| `:exception exception` | a .NET exception to raise, so that `catch` can match its type |

```lisp
(defexception Overdrawn (By))

(define (spend balance amount)
  (check-arg amount (<= amount balance) "no more than the balance"
    :title "Overdrawn" :hint "Pay something in first."
    :exception (new Overdrawn "Not enough money" (- amount balance)))
  (- balance amount))
```

`:blame` names the parameter itself, so it works from a function written inside the one that has it. Where there is no
expression for the argument, the whole call is underlined and the value shown: with `apply`, a function passed to `map`,
or one that `core.lsp` or .NET calls. A rest parameter is underlined when it took exactly one argument. A tail call is
underlined like any other.

The position is that of the argument from the moment the error is raised, so a `catch` inside the function sees it too,
and so does a check in a `lazy-seq` that is read later. Without `:blame`, the check itself is underlined.

`get`, `has?` and `put!` use `(check-on-error parameter test expected expression)`: it gives the expression's value,
and blames the parameter only if that fails and the test is false. An exception that .NET threw is left as it is, to be
caught by its type. The test costs nothing until something fails.

Raising an error does not read a lazy sequence in order to show it, as it may be endless: what has not been produced yet
is shown as `...`.

Calls that pass their checks pay only for the test.

## What code sees

Showing an error does not change the exception. `.Message` is still one line, ending in the line and column, and
`.Detail` leaves that off. So `catch` works on them as before.

## In a .NET host

`EvalException` and `ParseException` have a `Diagnostic`, and `DiagnosticRenderer` lays it out:

```csharp
try
{
    evaluator.EvalAll(source);
}
catch (Exception e) when (e is EvalException or ParseException)
{
    Console.Error.WriteLine(DiagnosticRenderer.Render(e, color: true));
}
```

`EvalAll` and `EvalAllAsync` keep the source for this. A host that parses and evaluates one expression at a time should
parse with `SourceStore.Parse(text, name)` rather than `Parser.ParseAll(text)`, or the source cannot be shown. The name
is optional.

A `Diagnostic` has these parts, all but the title optional:

| Part | Shown as |
| --- | --- |
| `Title` | the first line |
| `Primary` | a place in the source, underlined with `^`, with a label |
| `Secondary` | other places, underlined with `-`, with labels |
| `Text` | a paragraph below the source |
| `ExpectedIntro`, `Expected` | a sentence, then an indented value |
| `ActualIntro`, `Actual` | a sentence, then an indented value |
| `Hint` | a paragraph after those |
| `Calls` | the "Called from" lines, filled in by the evaluator |

A `Label` underlines the expression that starts at its position, or `Length` characters if that is set.

A function written in C# gives more than a message by setting `Details`:

```csharp
throw new EvalException("order is closed", default)
{
    Details = new Diagnostic("Order is closed") { Hint = "Make a new order." }
};
```

The evaluator fills in where the call was.
