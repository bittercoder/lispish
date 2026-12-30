---
name: writing-forms
description: What a new Lispish form needs before it is done - docs, friendly errors and a Playground example. Use BEFORE adding a special form, macro, built-in or public library function, or changing how one is written or what it does, even if the user only asked for the form itself.
---

# Writing forms

A form is done when a user can find it, read how to write it, understand what they got wrong and try it. A form that
only works isn't done.

## Where it goes

Try `src/Lispish/lib/core/*.lsp` first, as a function or a macro. Write C# only for what Lispish can't express. A special
form is a class of its own in `src/Lispish/Forms/<area>/`, listed in `Forms/BuiltInForms.cs`.

## Named options

A function that takes `:name value` options declares each one after `&key`, with its default: `[children &key
(max-restarts 3) (per 5000)]`. Editors read the list from there, show `[:max-restarts 3]` in the signature line, and
complete the keywords. Don't take them as a bare `& options`.

Describe each one after its default, `(per 5000 "the time in milliseconds that :max-restarts is counted in")`, with
`nil` where there is no default: `(x nil "the column along the axis")`. The descriptions are added to the doc, so the
docstring says what the function does and leaves the options to them.

Where the function hands the options on as a list, such as to a .NET built-in, keep the list and name the options too:
`[frame & options &key x y (title "")]`. `options` is what was written, so what was not given stays apart from `nil`, and
errors still point at the item at fault. A default written there only tells the reader, so it must match the one that
applies.

A function with options needs a call with and without them in `Evaluator.Usages.cs`, which `UsageTests` holds it to.

`&key` itself reports an unknown keyword, with the nearest name, and a keyword with no value. Don't write those checks
again. Check the values with `check-arg`, which points at the value written after the keyword.

A bare `&` stays for any number of like arguments, and for what `&key` can't say: a flag with no value, or options that
come before a last argument.

## Document it

Help text lives where the name is defined. Completion, hover and `(doc name)` all read it.

| The form is | Write |
| --- | --- |
| a `.lsp` function or macro | a docstring |
| a macro with its own syntax | also `(declare (shape ... (:example ...)))`, as `site/macro-shapes.md` shows |
| a C# built-in | `signature:` and `doc:` on `DefineBuiltin` |
| a special form | the signature and doc in its `Describe()` |

`DocRatchetTests` fails for a function or macro with no doc. Write one; don't add the name to `undocumented.txt`.
`DocstringTests` checks special forms.

A name also needs a chapter in the reference, `site/reference.txt`; the site build says if it has none. Add it to the
guide page for its topic in `site/`, following the `writing-docs` skill.

## Errors

Follow the `writing-errors` skill. List the ways the form can be written wrongly, run each, and record an error case for
each error.

## Playground example

Every new form appears in a Playground example. The examples are the files in `examples/playground/`, shown on the
Try It! page.

**Add to an example, or write one?** Read the titles and programs that are there. Add the form to the example that
already shows what it works with: a new `swap!` belongs in the Transactions example beside `dosync`. Write a new example
when the form opens a topic that no card covers.

Keep it **short and informative: 14 lines at most**, counting blank lines and comments. The site build refuses more. To
make room, cut what teaches least. If the form still doesn't fit, it needs its own example.

A file is headings, a blank line and the program:

```lisp
;; title: Transactions
;; topic: Concurrency
;; description: Change several values together, or not at all.
;; icon: transactions.svg

(def savings (tref 0))
(dosync (swap! savings + 30))
```

| Heading | Value |
| --- | --- |
| `title` | the card's name, two or three words |
| `topic` | the group it is under. Use one that exists unless none fits |
| `description` | one sentence saying what you can do with it |
| `icon` | a file in `examples/playground/icons/` |
| `watch` | optional, one line each: an expression the debugger shows at every step |
| `starter` | only for the chips above the editor. Don't add one unless asked |

The number at the start of a file's name sets the order; a topic sits where its first file does. An icon is a 24 by 24
line drawing drawn with `stroke="currentColor"`: copy one and change its path.

The program runs in a browser, so read `site/browser.md`: one thread, no files to read, no packages. It should end
without an error, unless showing one is the point. Comment only what the code can't say. Don't depend on timing.

Check it:

```sh
dotnet test --project tests/Lispish.Site.Tests   # loads and runs every example
pnpm test:wasm                                   # runs them in the browser's runtime
pnpm repl:web                                    # open the page and try yours, with Run and with Debug
```

## Before you finish

- [ ] Docstring or signature and doc, and `(doc name)` reads well.
- [ ] In the reference, and in the guide page for its topic.
- [ ] Each way to get it wrong has a friendly, recorded error.
- [ ] In a Playground example of 14 lines or fewer, which you have run.
- [ ] A note in `changes/`, as the `releasing` skill says.
