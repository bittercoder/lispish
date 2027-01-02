# Projects

A project is a folder with a `project.lsp` in it. The file says which version of Lispish the program needs, which
NuGet packages it uses and which file to run.

```lisp no-run
(project todo
  (:lispish "{{series}}")
  (:packages ("Newtonsoft.Json" "13.0.3"))
  (:main "src/app.lsp"))
```

`project.lsp` is data. Lispish reads it but doesn't evaluate it, so you can't call functions or define names in it.

## Starting a project

`lispish new` makes a project that you can run and test straight away:

```sh
lispish new console hello    # a command line program
lispish new web shop         # one that serves HTTP
```

`lispish new` also makes [libraries](making-libraries.md), with `library` or `extension` for the kind.

The folder gets `project.lsp`, a program in `src/`, a test in `tests/`, a `Dockerfile`, ignore files for git and Docker
and a README. It also gets `AGENTS.md`, which tells a [coding agent](agents.md) how to check its work. The project asks for the version of Lispish that made it, and so do the images in its `Dockerfile`.
New in 0.6.6, a project made on .NET 10 gets the images tagged `-net10.0`.

A name starts with a letter and holds letters, digits, `-` and `_`. `new` never writes over a file. If one of those
files is already there, it makes nothing.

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

[`lispish check`](testing.md#checking), [`lispish test`](testing.md), [`lispish upgrade`](upgrading.md) and
[`lispish publish`](publishing.md) work on a project too.

[`lispish-web`](web.md) reads the same file and takes the same forms, including `lispish-web repl`.

## The parts of the file

The name comes straight after `project`. `:lispish` and `:main` are required. `:packages` and `:language` aren't. Every file is in [strict mode](strict-mode.md) unless it says otherwise.
`(:language :types :loose)` turns strict mode off for the project.

`:main` is a path from the folder that holds `project.lsp`. It can't be a full path. Paths inside your program work as
they do in any file: [`load` and `require`](loading.md) read them from the file they're written in.

A package can be a [Lispish library](libraries.md), whose modules your program requires.

`:packages` lists each package as an id and a version, the same two strings that the `(package "id" "version")` form
takes. They're restored together, so NuGet chooses their dependencies once for all of them. `nuget.config` files are read
from the project's folder upwards.

Restoring needs the .NET SDK. If you haven't run `lispish restore`, running the project restores into a cache in your
user folder.

## Restoring

`lispish restore` downloads a project's packages into the project, so that it can run with no .NET SDK and no network:

```sh
lispish restore                  # the project in the current folder
lispish restore path/to/todo
```

It writes two things beside `project.lsp`:

| Path | Holds | Commit it |
| --- | --- | --- |
| `lispish.lock.json` | the version of every package, with those that others depend on | Yes |
| `.lispish/packages` | the assemblies, with native libraries for each platform that the packages support | No |

Later restores keep to the versions in the lock file, even for a version such as `"1.*"`. Changing `:packages` updates
it. `lispish restore --locked` never writes the lock file and fails if it would have to, which suits a build server.

`lispish` and `lispish-web` use the folder while it matches `:packages` and the lock file. When it doesn't, they restore
again if there's an SDK, using the lock file's versions. Without an SDK they stop with an error that says to run
`lispish restore`. A `(package ...)` form in your program also works without an SDK if `lispish restore` fetched that
version.

The folder is for one version of .NET. Restore with the same release that runs the project.

### Versions

`(:lispish "0.6")`, for example, means version 0.6.0 or later, up to the next version that may break your program.
While the major number is 0, a new minor version may. From 1.0, only a new major version may.

| The project asks for | It runs on |
| --- | --- |
| `"0.6"` | 0.6.0 up to, but not including, 0.7 |
| `"0.6.2"` | 0.6.2 up to, but not including, 0.7 |
| `"1.2"` | 1.2.0 up to, but not including, 2.0 |

A prerelease comes before its release. `"0.6"` doesn't run on 0.6.0-rc.1, so write `"0.6.0-rc.1"` to try a release
candidate. A prerelease of the next version that may break, such as 0.7.0-rc.1, doesn't run `"0.6"` either.

The version is checked first. A project written for a later Lispish is refused with both versions, even if it uses
parts that yours doesn't know:

```text
error: This Lispish is too old for the project
  ┌─ project.lsp:2:13
  │
2 │   (:lispish "99.0")
  │             ^^^^^^ the project needs Lispish 99.0

The project needs Lispish 99.0 or later (below 100.0), and this is Lispish {{version}}.

Install Lispish 99.0 or later, below 100.0. dotnet tool update --global lispish gets the latest release, and lispish-web is updated the same way.
```

## In a container

The [`lispish` image](installing.md#container-images) starts in `/app`. Mount a project there and it runs:

```sh
docker run --rm -v "$PWD:/app" ghcr.io/bittercoder/lispish:{{series}}
```

The `lispish-web` image has no .NET SDK. A project that lists `:packages` has to be
[restored first](installing.md#a-web-program-in-a-container).
