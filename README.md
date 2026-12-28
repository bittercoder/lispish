<picture>
  <source media="(prefers-color-scheme: dark)" srcset="brand/logo-dark.svg">
  <img src="brand/logo.svg" alt="Lispish" width="280">
</picture>

An indulgent, Lisp-derived language on the .NET runtime. The documentation is in [site/index.md](site/index.md), which reads as it is on GitHub, and is also built into a site,
whose examples run in the browser, on the interpreter compiled to WebAssembly.

The `Release` workflow releases a version from the notes in [`changes/`](changes/README.md).
[Installing a release](site/installing.md) says what it publishes, and [`release.yml`](.github/workflows/release.yml) how.
It pushes the packages to NuGet.org with
[Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing), so the repository keeps no
API key.

## Common tasks

Needs the .NET 11 SDK, Node 22 or later, and pnpm. There is nothing to install. .NET 10 still works: add
`-p:LispishFramework=net10.0` to a `dotnet` command, though the .NET union types are only there on .NET 11.

| Command | Does |
| --- | --- |
| `pnpm repl` | terminal REPL |
| `dotnet run --project src/Lispish -- check path` | report mistakes without running (see [site/testing.md](site/testing.md)) |
| `dotnet run --project src/Lispish -- test path` | run a project's tests |
| `dotnet run --project src/Lispish -- fmt src` | format `.lsp` files (see [site/formatter.md](site/formatter.md)) |
| `dotnet run --project src/Lispish -- lsp` | start the language server (see [site/editor-setup.md](site/editor-setup.md)) |
| `pnpm site` | build the documentation site, serve it at <http://127.0.0.1:8080/lispish/> and open it in Chrome |
| `pnpm repl:web` | the same, opening the Playground page |
| `pnpm site:build` | build the site, runtime included, into `artifacts/site` |
| `pnpm site:pages` | build the pages only, to check them quickly (examples won't run until the next full build) |
| `pnpm site:serve` | serve what is built (`--open` to open it) |
| `pnpm web` | serve `examples/todo-api` with `lispish-web` on port 5000 (see [site/web.md](site/web.md)) |
| `pnpm build` | build the solution |
| `pnpm test` | all tests: `test:dotnet`, `test:js`, then `test:wasm` |
| `pnpm bench` | all benchmarks |
| `pnpm clean` | remove build outputs, including `artifacts/` |

To change ports: `PORT=9000 pnpm site` (or `pnpm site:serve --port 9000`), and
`LISPISH_URLS=http://localhost:5050 pnpm web`. macOS's AirPlay Receiver often holds port 5000.

## Channels and flows

Tasks talk through channels (`chan`, `<!`, `>!`, `select`), and the `ch/` stages run the common shapes of a pipeline on
them: start at [site/channels.md](site/channels.md), or follow
[the channels tutorial](site/channels-tutorial.md). A `flow` writes a pipeline down as data, so that it can be checked,
drawn, run, watched live in VS Code or through the web host, tested by swapping its ends, debugged at a node and measured
through .NET metrics: start at [site/flows-overview.md](site/flows-overview.md), or follow
[the order pipeline tutorial](site/flows-tutorial.md). [`examples/flows/live-demo.lsp`](examples/flows/live-demo.lsp)
is a flow that is slow enough to watch.

## Data frames

`(require lispish.frames :as f)` gives you tables with named, typed columns: read them from CSV or JSON, filter, group and
join them, and draw them as tables or charts. Run a lazy plan over a large file, or query with SQL through DuckDB.
Start at [site/data-frames.md](site/data-frames.md), or follow
[the tutorial](site/frames-tutorial.md).

## The documentation site

`pnpm site:build` writes a static site to `artifacts/site`: a page for each page of `site/`, a reference made from the
language, a search index, and the runtime that the examples run on. All its addresses are relative, so it can be served from
any folder. `pnpm site` builds it and serves it under `/lispish/`; it has to be served, as browsers will not load
modules or WebAssembly from files.

The builder is `src/Lispish.Site`, the runtime `src/Lispish.Wasm`, and the logo and colours are in `brand/`.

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
