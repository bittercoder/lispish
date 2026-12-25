# Projects

A project is a folder with a `project.lsp` in it. The file says which version of Lispish the program needs, which
NuGet packages it uses and which file to run.

```lisp no-run
(project todo
  (:lispish "0.1")
  (:packages ("Newtonsoft.Json" "13.0.3"))
  (:main "src/app.lsp"))
```

`project.lsp` is data. Lispish reads it but doesn't evaluate it, so you can't call functions or define names in it.

## Running a project

```sh
lispish                        # the project in the current folder
lispish path/to/todo           # the project in a folder
lispish path/to/todo/project.lsp
```

Lispish checks the version, loads the packages and then runs the `:main` file. Arguments after the folder or the
project file are in `*args*`. To pass arguments to the project in the current folder, write `lispish . Ada`.

`lispish repl` starts the REPL. In a folder with no `project.lsp`, `lispish` alone starts it too. In a folder that has
one, `lispish` runs the project even when you pipe input to it.

Only the current folder is searched. `lispish src/app.lsp` runs that file on its own, without the version check or the
packages.

The [debugger](debugging.md) does treat a project's `:main` file as the project. It looks for the nearest
`project.lsp` in the file's folder and above.

[`lispish-web`](web.md) reads the same file and takes the same forms, including `lispish-web repl`.

## The parts of the file

The name comes straight after `project`. `:lispish` and `:main` are required, and `:packages` isn't.

`:main` is a path from the folder that holds `project.lsp`. It can't be a full path. Paths inside your program work as
they do in any file: [`load` and `require`](loading.md) read them from the file they're written in.

`:packages` lists each package as an id and a version, the same two strings that the
[`package` form](dotnet.md) takes. They're restored together, so NuGet chooses their dependencies once for all of them.
This needs the .NET SDK, and `nuget.config` files are read from the project's folder upwards.

## Versions

`(:lispish "0.1")` means version 0.1.0 or later, up to the next version that may break your program. While the major
number is 0, a new minor version may. From 1.0, only a new major version may.

| The project asks for | It runs on |
| --- | --- |
| `"0.1"` | 0.1.0 up to, but not including, 0.2 |
| `"0.1.3"` | 0.1.3 up to, but not including, 0.2 |
| `"1.2"` | 1.2.0 up to, but not including, 2.0 |

A prerelease comes before its release. `"0.1"` doesn't run on 0.1.0-rc.1, so write `"0.1.0-rc.1"` to try a release
candidate. A prerelease of the next version that may break, such as 0.2.0-rc.1, doesn't run `"0.1"` either.

The version is checked first. A project written for a later Lispish is refused with both versions, even if it uses
parts that yours doesn't know:

```text
error: This Lispish is too old for the project
  ┌─ project.lsp:2:13
  │
2 │   (:lispish "99.0")
  │             ^^^^^^ the project needs Lispish 99.0

The project needs Lispish 99.0 or later (below 100.0), and this is Lispish 0.1.0.
```

## In a container

The [`lispish` image](installing.md#container-images) starts in `/app`. Mount a project there and it runs:

```sh
docker run --rm -v "$PWD:/app" ghcr.io/bittercoder/lispish:0.1
```

The `lispish-web` image has no .NET SDK. A project that lists `:packages` can't run in it.
