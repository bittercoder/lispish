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

An upgrade from an earlier version to 0.6, 0.8 or {{next}} prints a note on what that version changed. One that
passes several of them prints each note.

Version 0.1 had no `lispish test`. If no file in `tests/` has a `deftest`, upgrade says so. Put each check in a
[test](testing.md) before you run `lispish test`.

`lispish upgrade --to 0.6.0` asks for a version you choose. The Lispish you run it with must be able to run that
version.

In a [library](making-libraries.md)'s folder, upgrade changes what the `.csproj` says of Lispish: the `Lispish`
metadata and the version of `lispish.abstractions`. Projects then need that version to use the next package you pack.
It lists under "Change these too" a version that it can't change, such as one written `$(...)` or one in a
`Directory.Packages.props` file.

### How long a deprecated name lasts

A name is [deprecated](deprecating.md) before it's removed. A name deprecated in 0.2 works in every 0.2 and 0.3 release,
and can be removed in 0.4 or later. While the major version is 0, that means one whole minor series after the one that
deprecated it.

The syntax change in 0.6 is an exception: the old forms were removed without being deprecated first.

So upgrade one minor version at a time. `lispish check` then shows each deprecated name you use, with its replacement,
while your program still runs.

## From 0.8

[Strict mode](strict-mode.md) is on by default in {{next}}. `lispish check` and your editor now report what they can't
tell, such as a value whose type is unknown. Your program runs the same way.

For a project from an earlier version, `lispish upgrade` adds a setting to `project.lsp` that turns strict mode off:

```text
(:language :types :loose)
```

So `check` reports what it did before. Delete the line when you're ready to fix what strict mode finds. Upgrade doesn't
add it to a project that already has a `:language` setting.

A script on its own and a [library](making-libraries.md) have no `project.lsp`. To keep one as it was, write
`(language :types :loose)` at the top of each file.

## From 0.7

A condition has to be `true` or `false` in Lispish 0.8.0. `nil` and other values are an error.

```lisp
(if nil 1 2)
;error> the condition nil is not a Boolean
```

Test for a value with [`some?`](conditionals.md), and take the first value that isn't `nil` with `??`. This applies to
`if`, `when`, `cond`, `while`, `not`, `and`, `or` and functions such as the one `filter` calls. In `cond`, write `:else`
for the last test.

[Records](records.md) and [union](unions.md) cases are now .NET classes:

```lisp
(defrecord book [title])

(def b (book "Emma"))
(:title b)
;=> "Emma"
```

- Write the fields in a vector, as `[title pages]`.
- Read a field with `(:title b)` or `(.Title b)`. The `book-title` readers are gone.

Run `lispish check`, then your tests. `check` doesn't find everything. It can miss:

- A condition whose value isn't known until the program runs, such as a value read from a map.
- A reader such as `book-title`.
- A `,` used to unquote. It's now whitespace, so no error is reported.
- A list passed to a method or parameter that takes a `List<T>`.
- Code that compares the printed text of a .NET enum value.

Other changes that can stop a program:

- The Common Lisp module is gone. Write `~` and `~@` to unquote, `\a` for a character and `[...]` for a vector.
- [.NET attributes](class-members.md) go in `(:meta ...)`, which replaces `:attributes`.
- A list or set is no longer copied into a [.NET collection](dotnet-types.md) that can be written to, such as
  `List<T>`. Make the copy with `new`, `cast` or `mutable-set`.
- .NET enum values print as .NET names them, such as `:Monday`. Change code that compares printed text.
- A `defenum` can't have two values that differ only by case or hyphens.
- Importing two different types by one name is an error.
- `lispish check` reports a [`match`](pattern-matching.md) that leaves out a case of a union.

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
(language :types :loose)   ; the old form is what this shows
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
