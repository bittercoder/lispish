# The 0.5.0 syntax

Working notes for the switch. Progress: the tracker artifact "Lispish 0.5.0 syntax switch". This directory is deleted
when 0.5.0 is merged.

## Reader

| Written | Reads as | From step |
|---|---|---|
| `[a b]` | a vector literal, items evaluated, as `#(a b)` is today | 3 |
| `~x`, `~@x` | `(unquote x)`, `(unquote-splicing x)` | 3 |
| `@x` | `(deref x)` | 3 |
| `\a` `\(` `\space` `\newline` `\tab` `\return` `\nul` `\u03BB` `\x41` | the characters that `#\...` reads today | 3 |
| `,` | whitespace | 10 |
| `#(f % %2 %&)` | `(lisp/fn [% %2 & %&] (f % %2 %&))` | 10 |

Unchanged: `'` `` ` `` `#'f` `{}` `#{}` `#C(re im)` `##Inf` `;` `#| |#`, numbers, keywords, `pkg:name`.

- `[` and `]` end a token, except that an array suffix stays part of the name it follows: `System.Byte[]`,
  `String[][]`, `Int32[,]`, `List<Int32[]>`.
- `~`, `@` and `\` are special only at the start of a token.
- A generic type's commas stay part of its name (`Dictionary<String,Int32>`), before and after step 10.

### `#(...)`

- The parameters keep the names written. `%` and `%1` are one argument, named as first written. An argument below the
  highest that isn't written is named `%n`. The highest is `%20`.
- The names can't collide with a program's, as only `#()` reads a name that way. `lisp/fn` can't be redefined.
- A `#()` in a template has its arguments renamed to fresh names each time, so code unquoted into it may use the
  arguments of a `#()` around the call.
- `%` is replaced everywhere inside, quoted or not, and in the braces of a `$` string.
- Errors at read time: a `#()` inside another, any other name that starts `%`, and a literal at the head.
- The list prints back as `#(...)`.

## Forms

| Today | 0.5.0 |
|---|---|
| `(define x v)` | `(def x v)` |
| `(define (f a b) body)` | `(defn f [a b] body)` |
| `(define-async (f a) body)` | `(defn-async f [a] body)` |
| `(lambda (a) body)`, `(=> ...)` | `(fn [a] body)` |
| `(async-lambda (a) body)` | `(fn-async [a] body)` |
| `(let (x 1) ...)` | `(let [x 1] ...)` |

- `defn` takes its docstring before the parameters, as Clojure does. A string that starts the body is still a
  docstring.
- `def` does what `define` does, at the top level and inside a function.
- Every form that binds names takes a vector: parameter lists, `let`-like bindings, record and class fields, method
  parameters, macro parameters, vector patterns. Clauses (`cond`, `case`, `match`, `receive`, `select`) stay lists.
- Steps 4 to 8 accept both the old list and the new vector. Step 9 makes the old one an error that says what to write.
- Not in 0.5.0: destructuring, multi-arity `defn`, `(fn name [..])`, `loop`/`recur`.

## Calling values

- `(:k coll)` and `(:k coll default)`: what `get` gives. `(:k nil)` is `nil`.
- `(map k)`, `(map k default)`: the entry. `(set x)`: `x` or `nil`. `(vector i)`: the item, an error out of range.
- They count as functions wherever one is taken (`map`, `filter`, `apply`, .NET delegates).
- Immutable maps, sets and vectors only; a mutable dictionary or set is not callable.
- `get` and `deref` stay. The rewrite tool does not replace calls to them.

## Readers

- A reader turns text into forms with source positions. Nothing past it may depend on s-expression text.
- A module can name the reader it brings. A top-level `(require that.module ...)` switches reader for the rest of the
  file; the REPL keeps it for later entries. This is decided from the text, without loading the module.
- The registry is internal in 0.5.0.
- A reader says what it supports (bracket completion, parinfer, formatting, highlighting); tools switch off the rest.
- `lispish.common-lisp` brings the Common Lisp reader: `,` `,@` unquote, `#\a` and `\a` are characters, `#(...)` is a
  vector, `[...]` is a vector, `~` and `@` are ordinary characters in names.
- In a file read that way, `lambda` is there whatever `:refer` names, and code written there keeps the old forms (below).
- Values print the 0.5.0 way everywhere: `[1 2 3]`, `\a`.

## Common Lisp mode

Code keeps the old forms if its reader says so (`ILispReader.KeepsOldForms`, which only the Common Lisp reader does), and
its position records it (`SourcePosition.KeepsOldForms`). There is no flag on the file, module or environment.

| Code | Keeps the old forms? |
|---|---|
| In a file, after a top-level require of the module | yes |
| A REPL or debugger entry read with that reader | yes |
| Written by a template | as the template was written, wherever the macro is called |
| Passed to a macro | as the caller wrote it |
| Between the braces of `$` | as the string that holds it, whose position all of it has |
| Built with `list` or `cons` | the list has no position; its quoted symbols have their own |

`lispish.common-lisp` is read as Lispish and written in the new forms, so its expansions never need the exception.

### For step 9

- Fold `FormPart.Bracketed` into `IsBindingList` (`src/Lispish.Abstractions/FormPart.cs`).
- Refuse `define`, `define-async`, `lambda`, `async-lambda` and `=>` only where the head symbol has a location and does
  not keep the old forms.
- Refuse a list of bindings at `BindingList.Of` only where the list has a location and does not keep them. A list with no
  position was built by code and is taken. Give `BindingList.Of` no other exception.
- Keep the kernel `lambda` and `define`: Common Lisp code calls them, not macros of the module.
- A host that requires the module in one `Parser.ParseAll` and evaluates a second text without the require gets the
  Lispish reader for the second, and so the refusals. A REPL keeps the reader.

### For step 7

- `lib/common-lisp.lsp` is converted, by the tool and by hand. The tool could not write these templates: `lisp/let` with
  computed bindings, `defrecord` with computed fields, and `lisp/defmethod` with computed parameters. Its notes that a
  macro "takes Common Lisp input" are about the module's own `defmacro` lines, which are converted.
- The tool keeps lists for `lambda`, `let`, `dotimes`, `defmethod` and `defclass` where the module is required, but
  rewrites `define`, `defmacro`, `doseq`, `defrecord` and the rest there too. That code may stay as it is written.
- `Lispish.Playground/Unavailable.cs` builds `(defmacro name (params) ...)` in C#. It runs for every playground
  evaluator, so it must be converted before step 9.
- `lispish check` reports names that the module's macros define or bind (`defun`, `let`, `loop`, `defstruct`) as not
  defined, as they declare no shapes. It did so before the switch.

### For step 8

- Converting `lib/core` moved lines, as `defn` puts the docstring before the parameters. A test that names a line there
  needs the new one.
- The tool leaves alone: groups in `(declare (shape ...))`, lists under an unquoted head such as `` `(~function (x)) ``,
  result comments (`;=>`, `;out>`), and messages that quote code.
- The tool rewrites what `define`, `lambda` and `async-lambda` say of themselves. They were put back by hand.
- `site/` already has its `#(...)` and `#\a` literals converted, but not all of its prose.

### Left old on purpose until step 9

- The signatures and examples of `define`, `lambda` and `async-lambda`.

## Baseline

At 67974c7e, 26 December 2026, no failures: 12,926 tests on .NET 11, 12,812 on .NET 10.
