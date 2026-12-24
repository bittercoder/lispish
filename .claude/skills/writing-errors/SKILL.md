---
name: writing-errors
description: The standard for Lispish error messages, warnings and hints, with a recipe and a test for each shape of error. Use BEFORE writing or changing anything that can fail or report a problem - a new or changed special form, macro, built-in, lib/core or .lsp function, .NET interop path, parser rule, process, channel, flow or async feature, LSP diagnostic or code action, a throw, raise-error, check-arg, EvalException, ParseException, Diagnostic or hint - even if the user didn't mention errors. Also use when fixing a bug whose symptom is a confusing message, a stack trace or silence.
---

# Writing Lispish errors

The aim is the best error messages of any Lisp. `site/error-messages.md` is the floor, not the ceiling.

**Every error answers three questions: what happened, where, and what do I do now?** A message without the third
isn't finished.

If your change adds a way to fail, you're done when you've run it wrong, read the output, and tested that output.

## Anatomy

```text
error: Type mismatch                       <- title: the kind of problem
  ┌─ input:2:8                             <- the caller's file, never the library's
  │
2 │ (+ 100 name)
  │        ^^^^ this is a String           <- the smallest expression at fault, with what it is

The + function expects arguments of this type:

    Number                                 <- expected

But this argument has this value:

    "Ada"                                  <- given

Did you mean ...?                          <- what to do now: a hint, with corrected code if you have it
```

| Part | `Diagnostic` member | Rule |
| --- | --- | --- |
| Title | `Title` | Short, names the kind: `Type mismatch`, `Unknown keyword`. Not a sentence with values in it |
| Caret | `Primary` | The offending argument or word, not the whole call. Its label reads on its own, as an editor shows only it |
| Other places | `Secondary` | Where the other half is: the definition, the first duplicate, the `(` left open, the `spawn` |
| Explanation | `Text` | Why, when the title and label don't say. One or two sentences |
| Expected, given | `Expected`, `ActualIntro`, `Actual` | Lispish type names and values |
| Fix | `Hint` | A concrete change, with the code |
| One line | exception message (`.Detail`) | What `catch` sees. `form: what's wrong, with the value`. Stands alone |

A docs link belongs in the hint only when the fix needs a page to explain (flows, sharing between processes). There is
no member for a link and no error codes yet, so don't invent a format.

## Wording

- Say what the reader wrote and what Lispish needs. "`swap!` expects a function", not "invalid cast".
- Plain English, present tense, short sentences. No "illegal", "invalid syntax", "bad input", "failed" on its own.
- Name things as the reader writes them, with the alias they use: `f/where`, `>!`, `:width`.
- Use the form's own name, even when a helper or macro did the work: `>!`, not `chan-put`; `select`, not `%alts`.
- Don't blame or joke. Don't say "simply" or "just".
- Hints: state one fix. "Did you mean total?" is fine for a near name. Don't phrase other advice as a question.
- Hint at the mistake people make from another language (`defn`, `(x 1)` pairs in `let`, `True`, `(m :a)`).
- Never guess confidently. One likely fix: say it. Several: list them. None: say what was expected and stop.
- One mistake, one error. Don't let a failure cascade into a second, stranger one.

## Never shown to a user

| Never | Instead |
| --- | --- |
| `%` names (`%alts`, `%server-check`, `cl-setf-frob`) | the public form that was written |
| a .NET stack trace, `InvalidCastException`, `Lispish.IntValue` | a Lispish error. Check the type before you cast |
| `LispishDefined.IntOrText`, `System.Threading.Tasks.Task<System.Object>`, "a value" | `IntOrText`, "a task", "a map". Add the case to `Blame.TypeName` |
| a path into `lib/core` or `common-lisp.lsp` | the caller's line |
| `(in expansion of unless)` for a macro the reader didn't write | the form they did write |
| a full path inside the message text | the location line has it |
| .NET's wording alone (`Value cannot be null. (Parameter 'key')`) | your own message. Keep .NET's exception as the cause so `catch` still works |
| `expected a list` from a helper the reader never called (`drop`, `first`) | a check at the public function's edge |
| silence, or a value, for input that's wrong (an unknown clause, an extra item) | an error |

## Which tool

| You're in | Use |
| --- | --- |
| `.lsp`, a bad argument | `check-arg` |
| `.lsp`, a check too costly to run every time | `check-on-error` |
| `.lsp`, anything else at run time | `raise-error` with `:title :blame :expected :actual :label :hint :exception` |
| C# built-in, one argument is wrong | `EvalException.Blaming(message, new Blame(index, "name", "Expected", value) { Hint = ... })` |
| C#, more to say | `new EvalException(message, at) { Explain = where => new Diagnostic(...) { ... } }` |
| C#, a name that isn't known | `Suggest.Similar`, `Suggest.DidYouMean`, `Suggest.Join` |
| C#, a special form with the wrong shape | `BadForm(message, form, env)`, and add the form to `PartsOf` in `Evaluator.PartWords.cs` |
| Text that doesn't parse | a case in `ParseDiagnostics.Describe`, and the matching quick fix in `CodeActions.cs` |

- Put costly work (suggestions, rereading source) in `Explain`. It runs only when the error is shown, so a `try` that
  catches the error pays nothing.
- Don't `throw (new System.ArgumentException "...")` from `.lsp` for a bad argument. It underlines library code and
  gives one line. Use `raise-error` with `:exception` if callers need to catch the .NET type.
- Don't throw with `default` position unless something will place it (a `Blame`, or a call that does `PlaceIn`).

## Recipes

"Bad, today" is real output. "Good" is what to produce: some of it is real and some is a target the renderer can
already draw but no code produces yet, so check before you claim it works.

### Wrong type of argument

```lisp
(define (set-volume level)
  (check-arg level (<= level 10) "a number from 0 to 10" :hint "Did you mean (set-volume 10)?")
  level)
(set-volume 11)
```

```text
error: Bad argument
  ┌─ input:4:13
  │
4 │ (set-volume 11)
  │             ^^ this is an Integer

The set-volume function expects this argument to be:

    a number from 0 to 10

But this argument has this value:

    11

Did you mean (set-volume 10)?
```

`expected` completes "expects this argument to be:", so write "a positive number", not "must be positive".

In C#, check before you cast, and blame the index:

```csharp
if (args[1] is not (ClosureValue or BuiltinFunction or GenericFunction))
    throw EvalException.Blaming($"swap!: expected a function, got {args[1].ToSyntax()}",
        new Blame(1, "swap!", "Function", args[1]) { Hint = "To set the atom to a value, use reset!." });
```

Bad, today (`(swap! a 5)`, and the REPL exits):

```text
Unhandled exception. System.InvalidCastException: Unable to cast object of type 'Lispish.IntValue' to type 'Lispish.ClosureValue'.
   at Lispish.Evaluator.Invoke(SExprBase function, SExprBase[] args, SourcePosition at, List call) in ...
```

Good:

```text
error: Type mismatch
  ┌─ input:2:10
  │
2 │ (swap! a 5)
  │          ^ this is an Integer

The swap! function expects this argument to be of this type:

    Function

But this argument has this value:

    5

swap! calls the function with the atom's value. To set the atom to 5, write (reset! a 5).
```

Two arguments that only clash with each other (`(= 0 "x")`) need both labelled. Don't call one of them "expected".

### Wrong number of arguments

Functions, lambdas, records, macros and generics get this free from `Evaluator.Arity.cs`:

```text
error: Wrong number of arguments
  ┌─ input:2:1
  │
1 │ (define (add a b) (+ a b))
  │         --------- add is defined here
2 │ (add 1 2 3)
  │ ^^^^^^^^^^^ 3 arguments given

The function add takes 2 arguments:

    (add a b)
```

C# built-ins and special forms don't. **Missing:** there's no shared arity helper for a built-in. Until there is,
write `name expects (name a b)` with the real signature, and say in `Explain` which part is missing or extra.

### Unknown name, key, option or clause

Point at the word. Suggest a near one. List the valid ones when there are few. Check **every** place your form reads a
keyword or clause name: an unknown one must never be ignored.

```csharp
throw new EvalException($"{form}: unknown option {word.ToSyntax()}", word.Position)
{
    Explain = _ => new Diagnostic("Unknown option")
    {
        Primary = new Label(default, $"{form} has no {word.ToSyntax()} option"),
        Hint = Suggest.DidYouMean(Suggest.Similar(word.Name, known))
            ?? $"Its options are {Suggest.Join(known)}."
    }
};
```

Bad, today:

```text
error: f: unknown keyword :widht; it takes :width
  ┌─ input:2:1
  │
2 │ (f :widht 2)
  │ ^^^^^^^^^^^^
```

Good:

```text
error: Unknown keyword
  ┌─ input:2:4
  │
1 │ (define (f &key width) width)
  │                 ----- f takes :width
2 │ (f :widht 2)
  │    ^^^^^^ f has no :widht keyword

Did you mean :width?

    (f :width 2)
```

### Data that doesn't match

Two things disagree: columns of different lengths, a repeated key, a missing union case. Mark both, give both numbers
or names, and show what to add. `Secondary` is the second place:

```csharp
new Diagnostic("Columns of different lengths")
{
    Primary = new Label(shortColumnAt, "1 value"),
    Secondary = [new Label(firstColumnAt, "2 values")],
    Hint = "Every column needs one value for each row."
}
```

For a missing case, write the clause to add, in the reader's syntax: `(string s) ...`.

### Bad syntax in a form or macro

Underline the part that's wrong, say the shape, and show the reader's own code rewritten if you can work it out
(`BadIf`, `BadCond`, `WithNamesHint` and `ExplainClauseWords` in `Evaluator.Corrections.cs` and
`Evaluator.ClauseWords.cs` do this). In C#, pass the sub-form's `Position`, not the form's.

For a macro, validate in the macro and use `raise-error`. **Missing:** a macro can't yet underline one of its
arguments. `check-arg` fails inside `defmacro` ("x is not one"), and `raise-error` underlines itself. Don't paper over
it; if your macro needs it, build the machinery or report the gap.

Bad, today:

```text
error: defclass: An empty list has no first item
```

Good:

```text
error: Unknown clause
  ┌─ input:3:4
  │
3 │   (cal :get n (reply n n)))
  │    ^^^ defserver has no cal clause

Did you mean call?

The clauses are init, call, tell, info and terminate.
```

### Failure inside a callback, process, task or flow

The error happens far from the code that set it up. Say both places.

- Primary: the expression that failed. Secondary: the `spawn`, `go`, node or clause that ran it, when you have its
  position. A flow node keeps `:loc` and `:form`; a process doesn't record where it was spawned yet (**missing**).
- Never drop the error. A library function that runs user code needs somewhere for it to go: the task, the channel,
  `ProcessCrashed`, `UnhandledAsyncError`, or the flow's error. Test that a script that does nothing else still says so.
- A library loop (`%server-check`, a supervisor) must raise with the user's form and line. An error with no `┌─` is a
  bug.
- A callback gets no argument expression (`map`, `apply`), so the whole call is underlined. Show the value, and name
  the function whose parameter rejected it.
- Say what a waiting caller should look at: "the server crashed; its error is above", not `:noproc`.

Good:

```text
error: Type mismatch
  ┌─ input:1:27
  │
1 │ (define (handle n) (first n))
  │                           ^ this is an Integer
2 │ (define p (spawn (async-lambda () (handle 5))))
  │           ------------------------------------ in the process started here

The first function expects this argument to be of this type:

    List

But this argument has this value:

    5
```

### .NET calls

Use `UnknownType`, `UnknownMember`, `NoneTakes` and `NeedsCalling` in `DotNet.Hints.cs`. Keep .NET's exception as
`InnerException`: code catches it by type. Where a Lispish function wraps .NET (`format`, `put!`), check the input
first so the reader sees Lispish terms.

## Where errors are shown

| Surface | What it shows | Check |
| --- | --- | --- |
| Script, REPL | `DiagnosticRenderer.Render` | Both catch only some exception types, so anything else kills the process |
| Browser | `DiagnosticRenderer.Style` (`PlaygroundSession.Fail`) | No files, no packages: say what to run locally (`Unavailable.cs`) |
| Editor | `Lispish.LanguageServer/Diagnostics.cs`: the label and hint of parse errors only | So the label must read alone. Add a warning in `Server.Analysis.cs` if it can be found without running |
| `catch`, exit reasons | the message and `.Detail` | One line, no library names |
| A host program | `EvalException.Diagnostic` | See `site/embedding-errors.md` |

## Fixes: today and designed

**Today** there's no fix object. Offer fixes as text: `Hint`, or `Expected` with `ExpectedIntro = "Did you mean:"` for
corrected code. `Evaluator.Corrections.cs` is the model: it rewrites the reader's own form, and gives nothing unless
the result has the right shape and is under `MaxCorrection` characters. Editor quick fixes exist for brackets, quotes,
block comments and exports only, in `CodeActions.cs`.

**Designed, NOT BUILT** - don't write code that assumes these exist:

- `Diagnostic.Fixes`: description, edits (position, length, new text) and confidence `Certain`, `Likely` or
  `Suggestion`. Written once, used by the terminal, REPL, editor, browser and JSON output.
- `raise-error ... :fix "(set-volume 10)"`, and a way for .NET exceptions to offer fixes.
- A test helper that applies each `Certain` fix and checks that the error is gone.

So today, write the hint so it could become a fix: one exact change, to one place, with the code. If you're building
the fix machinery, confidence means: **certain**, only one thing could have been meant; **likely**, one good guess
(a near name); **suggestion**, has placeholders or changes meaning. Never apply anything without being asked.

## Testing

Test the whole rendered text. A test of `.Message` alone misses the caret, the hint and every leak.

```csharp
[Fact]
public void An_unbound_symbol_suggests_a_similar_name()
{
    using var own = new Evaluator();
    var error = Assert.Throws<EvalException>(() => own.EvalAll("(define total 1)\n(+ totl 1)"));
    Assert.Equal("Unbound symbol: totl (line 2, column 4)", error.Message);
    Assert.Equal(
        """
        error: Unbound symbol
          ┌─ input:2:4
          │
        2 │ (+ totl 1)
          │    ^^^^ nothing is named totl

        Did you mean total?
        """.ReplaceLineEndings("\n"),
        DiagnosticRenderer.Render(error));
}
```

- Put the class in `tests/Lispish.Tests` with `[TestClass(DisableParallelization = true)]`, as `HintTests` and
  `BlameTests` do, because kept source is shared by the process.
- Use `ScriptFolder` for errors across files, to prove the caret is in the caller's file.
- Cover the ways a call is made: direct, from inside a function, through `apply` or `map`, from a macro, from a
  process or `go` block.
- A hint that proposes code: run that code and check that it works.
- Run one class: `dotnet test --project tests/Lispish.Tests --filter-class Lispish.Tests.HintTests`
  (first `export DOTNET_ROOT=$HOME/.dotnet11; export PATH=$DOTNET_ROOT:$PATH`).
- Then read the real output: write the mistake to a file and run `dotnet run --project src/Lispish -- file.lsp`, and
  again piped into the REPL.

## Before you finish

- [ ] I listed every way this can be called wrongly (type, count, name, shape, nil, empty, wrong context) and ran each.
- [ ] Nothing wrong is silently accepted, and no failure is silent.
- [ ] The caret is on the smallest wrong thing, in the caller's file.
- [ ] The title, label and one-line message each make sense alone.
- [ ] It says what was expected and what was given, in Lispish terms.
- [ ] It says what to do now, without guessing.
- [ ] Nothing from [never shown](#never-shown-to-a-user) appears.
- [ ] Tests assert the rendered output, and the proposed code runs.
- [ ] If behaviour or wording on the site changed, I updated `site/error-messages.md` (see the writing-docs skill).

## Going further (ideas, NOT BUILT)

Rust and Gleam report on a file. A Lisp has a running program.

- **Fix and resume:** the REPL offers to run the corrected entry, keeping what was already defined.
- **Condition-style choices:** supply a value for an unbound name, or skip a flow item, without restarting.
- **Inspect the failure:** `(last-error)` returns the diagnostic as data, with the values of the locals.
- **Examples from docstrings** shown when a call has the wrong shape.
- **Macro views:** show the reader's form beside the expansion, marking what failed.
- **Live values:** "this is `nil` because `(get m :b)` found no key; `m` has `:a`".
- **Process trees:** a crash shows who spawned it, its mailbox and what its supervisor will do.
- **`--errors=json`** so tools and agents get positions and fixes without parsing text.
- **`lispish explain <code>`** for the few errors that need a page.
