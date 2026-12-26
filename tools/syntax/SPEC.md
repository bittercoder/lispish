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
| `#(f % %2 %&)` | `(fn [p1 p2 & rest] (f p1 p2 rest))` | 10 |

Unchanged: `'` `` ` `` `#'f` `{}` `#{}` `#C(re im)` `##Inf` `;` `#| |#`, numbers, keywords, `pkg:name`.

- `[` and `]` end a token, except that an array suffix stays part of the name it follows: `System.Byte[]`,
  `String[][]`, `Int32[,]`, `List<Int32[]>`.
- `~`, `@` and `\` are special only at the start of a token.
- A generic type's commas stay part of its name (`Dictionary<String,Int32>`), before and after step 10.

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
- In a file read that way, `lambda` is there whatever `:refer` names, and the module's definition forms take lists.
- Values print the 0.5.0 way everywhere: `[1 2 3]`, `\a`.

## Baseline

At 67974c7e, 26 December 2026, no failures: 12,926 tests on .NET 11, 12,812 on .NET 10.
