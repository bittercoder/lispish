<a href="https://lispish.bittercoder.net/">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="brand/logo-dark.svg">
    <img src="brand/logo.svg" alt="Lispish" width="280">
  </picture>
</a>

Lispish is a Lisp-like language that runs on .NET. It comes with a REPL, and its VS Code extension gives you syntax
highlighting, autocomplete and a debugger. It also has strong support for asynchronous programming and data processing,
and you can use .NET libraries directly from your code.

Lispish isn't intended to replace C# in your day-to-day work. It's a language for personal projects and tooling, where
you can use a runtime you already know as a .NET developer, alongside the benefits of a Lisp-like language: a small,
consistent syntax, macros that let you add your own language constructs, and interactive development at the REPL.

[Website](https://lispish.bittercoder.net/) ·
[Try it in your browser](https://lispish.bittercoder.net/repl.html) ·
[Documentation](https://lispish.bittercoder.net/docs.html) ·
[Releases](https://lispish.bittercoder.net/releases.html)

## A short example

```lisp
(defn square [x] (* x x))

(map square (list 1 2 3))
;=> (1 4 9)

(System.String.Join ", " (list "a" "b" "c"))
;=> "a, b, c"

(.ToUpper "lispish")
;=> "LISPISH"
```

`System.String.Join` is the standard .NET method, and `.ToUpper` is an instance method of a .NET string. You call other
.NET libraries the same way.

## Features

| Area | What Lispish provides |
| --- | --- |
| Language | [macros](https://lispish.bittercoder.net/macros.html) and [pattern matching](https://lispish.bittercoder.net/pattern-matching.html) |
| Concurrency | [actors and processes](https://lispish.bittercoder.net/actors.html), [supervisors](https://lispish.bittercoder.net/supervisors.html), [channels](https://lispish.bittercoder.net/channels.html) and [flows](https://lispish.bittercoder.net/flows-overview.html) |
| Data | [data frames](https://lispish.bittercoder.net/data-frames.html), and [displaying charts and images](https://lispish.bittercoder.net/displayables.html) |
| Web | [serving HTTP](https://lispish.bittercoder.net/web.html) |
| .NET | [using .NET from Lispish](https://lispish.bittercoder.net/dotnet-overview.html) and [embedding Lispish in C#](https://lispish.bittercoder.net/embedding.html) |
| Errors | [error messages](https://lispish.bittercoder.net/error-messages.html) that show where the problem is, and often suggest a fix |
| Tools | [editor support](https://lispish.bittercoder.net/editor-setup.html), [debugging](https://lispish.bittercoder.net/debugging.html), [testing](https://lispish.bittercoder.net/testing.html) and a [formatter](https://lispish.bittercoder.net/formatter.html) |

Every name in the language is in the [reference](https://lispish.bittercoder.net/reference/index.html).

## Getting started

With the .NET 10 or .NET 11 SDK installed, run:

```sh
dotnet tool install --global lispish
lispish repl
```

Then work through [the tutorial](https://lispish.bittercoder.net/learn.html).
[Installing a release](https://lispish.bittercoder.net/installing.html) covers the web tool and the container images.

If you already know another language, there are introductions for
[C#](https://lispish.bittercoder.net/csharp-s-expressions.html) and
[Clojure](https://lispish.bittercoder.net/clojure.html) developers.

## Folder structure

| Folder | Contents |
| --- | --- |
| `src/Lispish` | the interpreter and the `lispish` tool: REPL, formatter, language server and debugger. The parts written in Lispish are in `lib/` |
| `src/Lispish.Abstractions` | the library that [extensions](https://lispish.bittercoder.net/extensions.html) reference |
| `src/Lispish.Web` | the `lispish-web` tool |
| `src/Lispish.Playground` | runs code for the examples on the site |
| `src/Lispish.Wasm` | the interpreter compiled to WebAssembly, for the browser |
| `src/Lispish.Site` | builds the documentation site |
| `tests/` | .NET and JavaScript tests. Recorded error messages are in `Lispish.Tests/ErrorCases` |
| `site/` | the documentation pages. `nav.txt` sets their order |
| `examples/` | example programs |
| `editors/vscode` | the VS Code extension |
| `benchmarks/` | benchmarks and [their results](benchmarks/README.md) |
| `brand/` | the logo and colours |
| `docker/` | Dockerfiles for the two container images |
| `scripts/` | helpers for releasing, testing and serving the site |
| `changes/` | notes for the next release |
| `.github/` | CI and release workflows |
| `.claude/skills/` | guidelines for errors, comments, docs and releases |

## Working on Lispish

You'll need the .NET 11 SDK, Node 22 or later, and pnpm. There are no packages to install first. .NET 10 still works if
you add `-p:LispishFramework=net10.0` to a `dotnet` command, though the .NET union types only exist on .NET 11.

| Command | Does |
| --- | --- |
| `pnpm repl` | terminal REPL |
| `dotnet run --project src/Lispish -- check path` | report mistakes without running ([testing](https://lispish.bittercoder.net/testing.html)) |
| `dotnet run --project src/Lispish -- test path` | run a project's tests |
| `dotnet run --project src/Lispish -- fmt src` | format `.lsp` files ([formatter](https://lispish.bittercoder.net/formatter.html)) |
| `dotnet run --project src/Lispish -- lsp` | start the language server ([editor setup](https://lispish.bittercoder.net/editor-setup.html)) |
| `pnpm site` | build the documentation site, serve it at <http://127.0.0.1:8080/lispish/> and open it in Chrome |
| `pnpm repl:web` | the same, opening the Try It! page |
| `pnpm site:build` | build the site, runtime included, into `artifacts/site` |
| `pnpm site:pages` | build the pages only, to check them quickly (examples won't run until the next full build) |
| `pnpm site:serve` | serve what is built (`--open` to open it) |
| `pnpm web` | serve `examples/todo-api` with `lispish-web` on port 5000 ([serving HTTP](https://lispish.bittercoder.net/web.html)) |
| `pnpm build` | build the solution |
| `pnpm test` | all tests: `test:dotnet`, `test:js`, then `test:wasm` |
| `pnpm bench` | all benchmarks |
| `pnpm clean` | remove build outputs, including `artifacts/` |

To change ports: `PORT=9000 pnpm site` (or `pnpm site:serve --port 9000`), and
`LISPISH_URLS=http://localhost:5050 pnpm web`. macOS's AirPlay Receiver often holds port 5000.

Every pull request and push to `main` runs the Debug tests on .NET 11. A nightly run also checks the Release builds,
.NET 10 and packing.

## How releases work

Merging and releasing are separate steps. You can merge small changes whenever they're ready. A version number is chosen
only when someone starts a release.

### Add a change note

If someone using Lispish would notice your change, add a file to [`changes/`](changes/README.md) in the same commit:

```markdown
---
bump: patch
type: fixed
---
`flatten` now looks inside vectors, as it does in Clojure.
```

`type` is `added`, `changed` or `fixed`. `bump` is `patch` for features and fixes, `minor` if a working program could
stop working, and `major` only when asked. Refactors, tests and CI changes need no note.

Leave version numbers, `CHANGELOG.md` and `v*` tags to the release. In a page of `site/`, write `{{next}}` where the new
version number would go. For the current version, write `{{series}}` (such as 0.8) or `{{version}}` (such as 0.8.0).
The site builder fills them in.

### Run the release

```sh
gh workflow run release.yml                                    # the version comes from the notes
gh workflow run release.yml -f summary="What it is about."     # with a line at the top of the notes
gh workflow run release.yml -f version=0.7.0-rc.1              # a chosen version, here a prerelease
```

Before you run it, read the notes in `changes/` and check that the last nightly `Full` run passed. The
[`Release` workflow](.github/workflows/release.yml) then:

1. turns the notes into a `CHANGELOG.md` entry, committed on a release branch
2. tests and packs that commit, and tries installing the result
3. merges it into `main` and tags it
4. pushes the container images to ghcr.io and makes a GitHub release
5. publishes the packages to NuGet.org, then the VS Code extension and the docs

A prerelease is tagged and published without being merged into `main`, and it leaves the extension and docs as they are.
NuGet.org takes the packages by
[Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing), so the repository keeps no
API key.

If a run fails before the tag, fix `main` and run it again. After the tag, use "Re-run failed jobs", because a version on
NuGet.org can't be taken back.

### Where the docs end up

| Address | Built from |
| --- | --- |
| <https://lispish.bittercoder.net/> | the `docs-stable` branch, which each release moves to its tag |
| <https://lispish.bittercoder.net/preview/> | `main` |

To fix the released docs between releases, fix `main`, cherry-pick the commit to `docs-stable` and run
`gh workflow run pages.yml`. The next release resets that branch, so a fix made only there is lost.

## The documentation site

`pnpm site:build` writes a static site to `artifacts/site`: a page for each page of `site/`, a reference made from the
language, a search index, and the runtime that the examples run on. All its addresses are relative, so it can be served
from any folder. It does have to be served, as browsers won't load modules or WebAssembly from files.

### Writing pages

Follow the [writing style guide](.claude/skills/writing-docs/SKILL.md) for the words. Claude Code loads it as a skill.

A page is a Markdown file in `site/`, and must have a `# Title` heading. List each in `site/nav.txt`, in the order of
the navigation; a line such as `{data: Data}` there starts a section, and a line in square brackets starts a chapter of
it. The cards on `site/docs.md`, the documentation's home, are written by hand. Link to other pages by their `.md` file, with a
relative address. A link to a page that is missing fails the build.

A fence marked `lisp` becomes an example that can be run and edited, on its own: it sees nothing that another defined.
Mark it `lisp no-run` if it is only to be read, as for what a browser cannot do. Where there is room, an example is
set beside the text between it and the heading or example before it, so put what introduces it there.

Comments in an example say what it does, and `pnpm test` checks them:

```lisp
(+ 1 2)
;=> 3
(System.Console:WriteLine "hi")
;out> hi
(no-such-function)
;error> Unbound symbol
```

`;=>` is the value of the expression before it, `;out>` a line that was printed, and `;error>` part of the message of
the error it fails with, after which nothing more may follow. The checks run on your machine rather than in a browser,
so mark an example `no-run` if it depends on the browser.

## License

Lispish is released under the [MIT License](LICENSE).
