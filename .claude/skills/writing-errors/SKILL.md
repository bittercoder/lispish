---
name: writing-errors
description: The standard for Lispish error messages, warnings and hints, with a recipe and a test for each shape of error. Use BEFORE writing or changing anything that can fail or report a problem - a new or changed special form, macro, built-in, lib/core or .lsp function, .NET interop path, parser rule, process, channel, flow or async feature, LSP diagnostic or code action, a throw, raise-error, check-arg, EvalException, ParseException, Diagnostic or hint - even if the user didn't mention errors. Also use when fixing a bug whose symptom is a confusing message, a stack trace or silence.
---

# Writing Lispish errors

The aim is the best error messages of any Lisp. `site/error-messages.md` is the floor, not the ceiling.

**Every error answers three questions: what happened, where, and what do I do now?** A message without the third
isn't finished.

**The rule: every new kind of error has an error case that records what the user sees, and you have read it.** An error
without one isn't done, and the test suite fails until it has one (see [Error cases](#error-cases)). Rewording an
error counts.

If your change adds a way to fail, you're done when you've run it wrong, read the output, and recorded that output.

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
| Fix | `Hint`, `Fixes` | A concrete change, with the code. An exact edit is a [fix](#fixes) |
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
| `%` names (`%alts`, `%server-check`, `%fr-state`) | the public form that was written |
| a .NET stack trace, `InvalidCastException`, `Lispish.IntValue` | a Lispish error. Check the type before you cast |
| `LispishDefined.IntOrText`, `System.Threading.Tasks.Task<System.Object>`, "a value" | `IntOrText`, "a task", "a map". Add the case to `Blame.TypeName` |
| a path into `lib/core` or a library | the caller's line |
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
| Text that doesn't parse | a case in `ParseDiagnostics.Describe` with its repair, which the editor offers too |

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
(defn set-volume [level]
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

Two arguments that only clash with each other (`(= 0 "x")`) need both labelled. Don't call one of them "expected". In
C#, give the `Blame` its `Other` argument.

### Wrong number of arguments

Functions, lambdas, records, macros and generics get this free from `Evaluator.Arity.cs`:

```text
error: Wrong number of arguments
  ┌─ input:2:1
  │
1 │ (defn add [a b] (+ a b))
  │       --- add is defined here
2 │ (add 1 2 3)
  │ ^^^^^^^^^^^ 3 arguments given

The function add takes 2 arguments:

    (add a b)
```

C# built-ins and special forms don't. **Missing:** there's no shared arity helper for a built-in. Until there is,
write `name expects (name a b)` with the real signature, and say in `Explain` which part is missing or extra.

### Unknown name, key, option or clause

A function that takes a name quoted or as a string also gets it bare, which is an unbound symbol before the function
runs. See "A name that has to be quoted" in the `writing-forms` skill.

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
1 │ (defn f [&key width] width)
  │               ----- f takes :width
2 │ (f :widht 2)
  │    ^^^^^^ f has no :widht keyword

Did you mean :width?

    (f :width 2)
```

Keywords of a function come from `&key`, which already reports these: "unknown keyword :widht; it takes :width" and
":width has no value". Declare the options that way (see the `writing-forms` skill) instead of writing the checks.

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

For a macro, validate in the macro. `check-arg`, or `raise-error` with `:blame`, naming a parameter of the macro,
underlines the code that was passed for it. A `raise-error` or `throw` that blames nothing is shown at the macro's call.
For a part inside an argument, such as one clause, use `%syntax-error` or `%unknown-word` (built-in libraries only).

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
1 │ (defn handle [n] (first n))
  │                         ^ this is an Integer
2 │ (def p (spawn (fn-async [] (handle 5))))
  │        -------------------------------- in the process started here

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
| Editor | `src/Lispish/LanguageServer/Diagnostics.cs`: the label and hint, with each fix as a quick fix | So the label must read alone. Add a warning in `Server.BadForms.cs` or `Server.Analysis.cs` if it can be found without running |
| `--errors=json` | `DiagnosticJson.cs`: every part of the diagnostic | A new part of `Diagnostic` is added there and in `site/errors-as-json.md` |
| `catch`, exit reasons | the message and `.Detail` | One line, no library names |
| A host program | `EvalException.Diagnostic` | See `site/embedding-errors.md` |

## Fixes

**Propose a fix wherever one exact edit would put the error right.** `Diagnostic.Fixes` holds them. Each has a `Title`
(read on its own, as in an editor's quick fix list), `Edits` (position, length, new text) and a `Confidence`.

| Confidence | Means | The corpus test |
| --- | --- | --- |
| `Certain` | only one thing could have been meant, and the result was checked to fit (`then`/`else` in `if`) | applies it, and nothing may go wrong |
| `Likely` | one good guess: the only near name, the indentation's `)` | applies it, and the error's title must be gone |
| `Suggestion` | one of several, changes meaning, or has a `<placeholder>` | only checks that the result reads |

**Never guess confidently.** One plausible fix: offer it. Several: offer each as a `Suggestion`. None: say what was
expected and stop. Don't offer a `%` name, or an edit the reader can't see the point of.

| To offer | Use |
| --- | --- |
| a near name, keyword or member | `FixEdits.Renames(at, written, Suggest.Similar(written, known))` |
| a form written another way | `FixEdits.Rewrite(at, form, corrected, title, confidence)`, or `Corrected(...)` in `Evaluator.Corrections.cs` |
| code in place of an argument, from `.lsp` | `raise-error` or `check-arg` with `:fix "10"` (or `:fixes`, `:fix-title`, `:confidence`) |
| the same from C# | `Fix.Replace(at, code)` |
| a fix from a host's exception | implement `IOffersFixes` |

- Build fixes inside `Explain`, so they cost nothing until the error is shown.
- `FixEdits` checks that the text at the position says what you think. It returns null for code a macro made, so have
  something to say without the fix.
- Edit as little as will do it: comments and layout are kept.
- **How it's shown:** `Hint` introduces the corrected lines; with no hint, each fix's title does. Write a hint that
  ends `Did you mean:` or says the thing to do, and give the fix a title of its own.
- An edit's `At` says which file or entry it's in. A parse error's edits are in `Diagnostic.Source`.
- Nothing applies a fix unless asked. The editor offers them as quick fixes, and `--errors=json` lists them.
  **Not built yet:** `(fix)` in the REPL and an apply button in the browser.

## Error cases

`tests/Lispish.Tests/ErrorCases` holds programs that go wrong and exactly what `lispish` shows for each.

**Add one.** Write `ErrorCases/<area>-<mistake>.lsp`: the smallest program a person would write that hits your error,
one mistake to a file. For an error across files, make a folder `<name>/` with `main.lsp` and the files it requires.
An error in a process or `go` block needs the program to wait for it: `(<! (timeout 200))`.

**Record it.**

```sh
scripts/record-errors.sh
```

This writes `<name>.txt` for each case and takes what you fixed off the allow lists. Then read the `.txt`, and read `git diff tests/Lispish.Tests/ErrorCases` for outputs you changed without meaning to.

**Judge it** against this page: is the caret on the smallest wrong thing, does the label read alone, would a newcomer
know what to type next? The tests check what a program can (the rules below). The rest is yours to read.

| Rule | Fails when |
| --- | --- |
| `silent`, `crash`, `stack-trace` | nothing is reported, or a .NET exception gets out |
| `location`, `caret`, `label` | no line of the program, no `^`, or nothing written under it |
| `title` | the title is over 60 characters or holds `(`, `"` or `: ` |
| `next-step` | the diagnostic has no `Hint`, `Expected` or fix |
| `percent-name`, `clr-name`, `dotnet-wording` | `%` names, .NET type names or .NET's wording that the program didn't write |
| `library-path`, `absolute-path`, `expansion` | a library file, a full path, or `(in expansion of x)` for a macro the program didn't use |
| `one-error` | one mistake shows two errors |

A new rule goes in `ErrorCriteria.cs`, with a test in `ErrorCriteriaTests.cs`.

**The two lists only shrink.**

- `ErrorCases/allowed.txt`: rules that older errors break, as `case: rule: reason`. Recording removes what is fixed and
  never adds. Don't add your own error to it; fix the error. If a rule is truly wrong for a case, add the line by hand
  with a reason, and say so in your report.
- `ErrorCases/uncovered-raise-sites.txt`: places that raise an error and that no case reaches yet. A site is a `throw` in
  C#, or a `raise-error`, `check-arg`, `check-on-error` or `throw` in a library. It is listed by its file and its text,
  so moving it is free. A new one, or an old one you reword, fails `RaiseSiteTests` until a case reaches it.

A case reaches a site only if the error raised there is the one shown. Code that a script can't run (`web.lsp`, the
browser host) stays on the list; test it in that project and add its line by hand.

**After a merge** that brought in raise sites or changed messages without cases:

```sh
scripts/record-errors.sh --accept-new
```

It re-records every output and also lists the new sites. Only the person merging uses it, and reads both diffs: each
line added to `uncovered-raise-sites.txt` is a case that someone still owes. Resolve conflicts in the `.txt` files and
in `uncovered-raise-sites.txt` by taking either side, then run the command. Keep both sides of `allowed.txt`.

## Testing

Start with an error case. Write a unit test as well for what a golden file can't show: the
exception type, `.Message`, calls through `apply` or a host program, or that a proposed fix runs.

Test the whole rendered text. A test of `.Message` alone misses the caret, the hint and every leak.

```csharp
[Fact]
public void An_unbound_symbol_suggests_a_similar_name()
{
    using var own = new Evaluator();
    var error = Assert.Throws<EvalException>(() => own.EvalAll("(def total 1)\n(+ totl 1)"));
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
- A hint that proposes code: make it a fix, and the corpus test applies and runs it. Otherwise run the code yourself.
- Run one class: `dotnet test --project tests/Lispish.Tests --filter-class Lispish.Tests.HintTests`
  (first `export DOTNET_ROOT=$HOME/.dotnet11; export PATH=$DOTNET_ROOT:$PATH`).
- Then read the real output: write the mistake to a file and run `dotnet run --project src/Lispish -- file.lsp`, and
  again piped into the REPL.

## Before you finish

- [ ] Each new or reworded error has an error case, recorded with `scripts/record-errors.sh`, and I read its `.txt`.
- [ ] I added nothing to `allowed.txt` or `uncovered-raise-sites.txt`.
- [ ] I listed every way this can be called wrongly (type, count, name, shape, nil, empty, wrong context) and ran each.
- [ ] Nothing wrong is silently accepted, and no failure is silent.
- [ ] The caret is on the smallest wrong thing, in the caller's file.
- [ ] The title, label and one-line message each make sense alone.
- [ ] It says what was expected and what was given, in Lispish terms.
- [ ] It says what to do now, without guessing.
- [ ] Where one exact edit would put it right, there is a fix, and its confidence is honest.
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
- **`lispish explain <code>`** for the few errors that need a page.
