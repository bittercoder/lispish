# Lispish

A Lisp for .NET with Clojure-style forms. See [docs/](docs/) for the language and `site/` for the documentation site.

## Common tasks

Needs the .NET 10 SDK, Node 22 or later, and pnpm. There is nothing to install.

| Command | Does |
| --- | --- |
| `pnpm repl` | terminal REPL |
| `pnpm site` | build the documentation site, serve it at <http://127.0.0.1:8080/lispish/> and open it in Chrome |
| `pnpm repl:web` | the same, opening the web REPL page |
| `pnpm site:build` | build the site, runtime included, into `artifacts/site` |
| `pnpm site:pages` | build the pages only, to check them quickly (examples won't run until the next full build) |
| `pnpm site:serve` | serve what is built (`--open` to open it) |
| `pnpm web` | serve `examples/todo-api` with `lispish-web` on port 5000 (see [docs/web.md](docs/web.md)) |
| `pnpm build` | build the solution |
| `pnpm test` | all tests: `test:dotnet`, `test:js`, then `test:wasm` |
| `pnpm bench` | all benchmarks |
| `pnpm clean` | remove build outputs, including `artifacts/` |

To change ports: `PORT=9000 pnpm site` (or `pnpm site:serve --port 9000`), and
`LISPISH_URLS=http://localhost:5050 pnpm web`. macOS's AirPlay Receiver often holds port 5000.
