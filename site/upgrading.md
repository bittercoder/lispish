# Upgrading

`lispish upgrade` moves a [project](projects.md) to the version of Lispish you have installed. Update the tool, then
upgrade, check and test:

```sh
dotnet tool update --global lispish
lispish upgrade
lispish check
lispish test
```

## What upgrade changes

It rewrites the version in `(:lispish "...")` and leaves the rest of `project.lsp` as you wrote it. A project with
`:packages` is [restored](projects.md#restoring), so that `lispish.lock.json` is current. If restoring fails,
`project.lsp` is put back.

Upgrade then lists other places that name an old version: the `ghcr.io/bittercoder/lispish` images in Dockerfiles,
`.yml` and `.yaml` files in the project's folder. You change those yourself.

```text
project.lsp: (:lispish "0.5") is now (:lispish "0.6").
Change these too:
  Dockerfile:1: ghcr.io/bittercoder/lispish:0.5 to ghcr.io/bittercoder/lispish:0.6
The syntax changed in Lispish 0.6: def, defn and fn replace define and lambda, and names are bound in [ ].
lispish check shows what to write, but it can't find every change. A comma is now whitespace, so unquote with ~
and ~@. #(...) is now a function, so write a vector as [...].
See https://lispish.bittercoder.net/upgrading.html#from-05
Next: lispish check, then lispish test.
```

Version 0.1 had no `lispish test`. If no file in `tests/` has a `deftest`, upgrade says so. Put each check in a
[test](testing.md) before you run `lispish test`.

`lispish upgrade --to 0.6.0` asks for a version you choose. The Lispish you run it with must be able to run that
version.

In a [library](making-libraries.md)'s folder, upgrade changes what the `.csproj` says of Lispish: the `Lispish`
metadata and the version of `lispish.abstractions`. Projects then need that version to use the next package you pack.
It lists under "Change these too" a version that it can't change, such as one written `$(...)` or one in a
`Directory.Packages.props` file.

## From 0.7

Lispish {{next}} has no Common Lisp module. A project that used it has to be rewritten in Lispish's own forms. Unquote
with `~` and `~@`, write characters as `\a` and vectors as `[...]`.

## From 0.6

Lispish 0.7.0 reports mistakes in options that 0.6 ignored:

- A misspelled option of `forward`, `flow/graph`, `flow/->mermaid`, `flow/->dot` or `flow/->svg` is an error.
- An option written twice is an error for [supervisors](supervisors.md) and the flow functions too.

```lisp
(flow/graph "shop" :docs "Takes orders")
;error> flow/graph: unknown keyword :docs
```

The messages for unknown, missing and repeated options changed, for example to `unknown keyword :sep`. Change tests
that compare the old text.

## From 0.5

Lispish 0.6 changed how code is written, to be much as Clojure is. The old forms, lists of names and literals are
errors that say what to write. Your editor offers to rewrite most of them.

```lisp
(define (add a b) (+ a b))
;error> define: write defn instead
```

| Before | Now |
| --- | --- |
| `define` | [`def` and `defn`](functions.md) |
| `define-async` | `defn-async` |
| `lambda`, `=>` | [`fn`](lambdas.md) |
| `async-lambda` | `fn-async` |
| `(let (x 1) x)`, and other lists of names | `(let [x 1] x)` |
| `#(1 2)` | `[1 2]` |
| `#\a` | `\a` |
| `,x` and `,@xs` | `~x` and `~@xs` |

An old literal, such as `#\a`, stops the reading of its file. Run `lispish check` again after you fix one.

It can't find three changes, so look for them yourself:

- A comma is whitespace, so `` `(f ,x) `` now holds the name `x`. No error is reported for the template.
- `#(...)` is a [short function](lambdas.md#short-functions). One that was a vector may still read as a function.
- Vectors print as `[1 2 3]` and characters as `\a`. Change code and tests that compare printed values.

A [library](libraries.md) package that holds modules and was made for a Lispish before 0.6 doesn't load. Its author has
to [upgrade it](making-libraries.md), rewrite what `lispish check` shows and pack it again.

## How long a deprecated name lasts

A name is [deprecated](deprecating.md) before it's removed. A name deprecated in 0.2 works in every 0.2 and 0.3 release,
and can be removed in 0.4 or later. While the major version is 0, that means one whole minor series after the one that
deprecated it.

The syntax change in 0.6 is an exception: the old forms were removed without being deprecated first.

So upgrade one minor version at a time. `lispish check` then shows each deprecated name you use, with its replacement,
while your program still runs.
