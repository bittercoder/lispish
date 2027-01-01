# Libraries in packages

A *library* is a NuGet package that holds `.lsp` files. A [project](projects.md) lists the package and requires its
modules. Releases from 0.5.0 can use libraries. To write one, see [Making a library](making-libraries.md).

```lisp no-run
(project greeter
  (:lispish "{{series}}")
  (:packages ("Acme.Strings" "1.0.0"))
  (:main "app.lsp"))
```

```lisp no-run
; app.lsp
(require acme.strings :as s)
(println (s/shout "hello"))
```

[`lispish restore`](projects.md#restoring) gets the package as it gets any other. `lispish`, `lispish-web`,
`lispish check`, `lispish test` and `lispish publish` then see its modules. A restored or published folder runs with no
.NET SDK and no network.

## What a module sees

A module of a package is apart from the program. It sees the language, its own package and the packages that its package
depends on. It can't see names that the program defines, or files on disk.

- Name other packages as `PackageReference` items in the `.csproj`. The `(package ...)` form is an error in a library.
- `(require "helper.lsp")` reads a file from the same folder of the package.
- A `require` that a macro of the library writes means what it means in the library. A module or path that the caller
  passes to the macro, or that the macro builds with code, is found from the file that calls it.
- `load` is an error in a library, because what it defines would be global.

The project can require only the packages that it lists. To require a module of a dependency, list that package too.

A file of the program comes before a package module of the same name. Two listed packages can't have a module of one
name. That can only happen when one id starts with the other, as with `Acme` and `Acme.Strings`.

## Errors and editors

An error inside a library shows the library's source, with the package and version in the file name:

```text
  ┌─ package:Acme.Strings/1.0.0/acme/strings.lsp:5:3
```

Editors read a project's modules from what `lispish restore` wrote, so run it after you change `:packages`. Completion,
hover and signature help then include them. Go to definition opens a copy of the file, and names from a package can't be
renamed.

Editors don't run a package's C# code. They take the names that the attribute lists as defined. If an extension lists
none, they don't warn about undefined names in that project. `lispish check` runs the extension and does warn.

In a script or the REPL, `(package "Acme.Strings" "1.0.0")` loads a library, and you can require its modules afterwards.
The REPL doesn't read `project.lsp`.
