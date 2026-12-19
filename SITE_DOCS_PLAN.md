# Plan: make `site/` the only documentation

For an orchestrating agent that hands batches to subagents.

## Goal

Everything a user needs is in `site/`, `docs/` is deleted, nothing refers to it, and `pnpm test` passes.

## Orchestrator

1. Make a worktree `../lispish-site-docs` on branch `site-docs` from `main`. Other sessions share this repo, so no one
   works in the main checkout. Commit this plan there first, so that subagent branches can see it.
2. Give each batch its own worktree and branch (`site-docs-<batch>`) from `site-docs`, and run batches A to F at once.
3. As each finishes, review the diff, check its migration report against the old file, and merge it into `site-docs`.
4. Do batch G, then report. Do not merge into `main` or push without being asked.

## Rules for every subagent (put these in each prompt)

- Read "Writing pages" in `README.md`, and two existing pages, and match their voice.
- The site is for people using Lispish. Move everything from your `docs/` files that a user could need. Leave out
  implementation notes; if one would help a maintainer, put it in a comment beside the code (comments only).
- Where a site page already covers a topic, merge into it and do not repeat it.
- `docs/` may be out of date: check behaviour against the source and tests.
- A `lisp` fence runs on its own in the browser. Use `;=>`, `;out>` and `;error>` comments so tests check it. Use
  `lisp no-run` only for what the browser cannot do, and run that code locally to prove it works.
- A page you add needs its line in `site/nav.txt`, or the build fails. Change no other line there.
- Do not edit `site/index.md`, `site/browser.md` or `README.md`, and do not delete anything in `docs/`: batch G does.
- Do not link to a page another batch is creating (a missing link fails the build). List wanted links in the report.
- Edit only what your batch names. Do not change code behaviour. Report bugs or surprises instead.
- Check with `dotnet test tests/Lispish.Site.Tests` and `pnpm site:pages`. Commit each logical step.
- Report: files changed, what was run and its result, wanted links, and for each section of each `docs/` file where it
  went, or why it was dropped.

## Batches

### A. Web apps
`docs/web.md` into a new `site/web.md`. Also read `src/Lispish.Web/`, `examples/todo-api/todo.lsp` and
`tests/Lispish.Web.Tests/`. Order: hello endpoint and how to run it; `defendpoints` (binding, return types, status
codes); request and response classes (link `classes.md`); result helpers; `service` and lifetimes;
`configure-services` and `configure-app`; async; the todo example with `curl` calls. Server code is `no-run`, so start
each sample with `lispish-web` and request it.

### B. Tooling
`docs/formatter.md` into a new `site/formatter.md`; `docs/language-server.md` into a new `site/editor-setup.md`.
Also read `editors/vscode/` and `FormatCommand.cs`. Keep what the editor features, diagnostics, workspace and settings
do for a user, in plain terms rather than LSP request names. Split into a second page if it runs long. Run each command
shown.

### C. Errors and embedding
`docs/errors.md` into `errors.md`, `error-messages.md` and `raising-errors.md`, with its ".NET host" part, and the
"Hosting" part of `docs/async.md`, in a new `site/embedding.md`. Embedding covers: reference the project; run source
and read the result; pass values in and out; catch and render `EvalException` and `ParseException`; `Diagnostic` and
`Details`; `EvalAllAsync`. Compile and run every C# sample in a scratch project outside the repo.

### D. Language guides already on the site
Compare and merge, adding only what is missing:

| From `docs/` | Into |
| --- | --- |
| `async.md`, except "Hosting" | `async.md`, `async-dotnet.md` |
| `classes.md` | `classes.md`, `interfaces.md`, `class-members.md` |
| `modules.md` | `modules.md`, `loading.md` |
| `common-lisp-examples.md` | `common-lisp.md` |

The Common Lisp file is mostly a dated survey. Keep only the differences and limits that still hold (including
`defmethod` on core generics), and drop the rest.

### E. Core functions: lists, sequences, strings
Short runnable examples beside related material.

| Names | Page |
| --- | --- |
| `caar` to `cddddr`, `list?` | `lists.md` |
| `reverse` | `sequences.md` |
| `constantly` | `functions.md` |
| `pad-left`, `pad-right`, `pr-str` | `strings.md` |
| `ordered?` | read it first, then place it by what it does (likely `numbers.md`) |

### F. Core functions: maps, records, processes

| Names | Page |
| --- | --- |
| `map-get`, `map-has?` | `collections.md` |
| `record-fields`, `forget-record` | `records.md` |
| `pid?`, `ref?`, `receive-message`, `receive-timeout?` | `processes.md` |
| `read-interpolation` | `interpolation.md` |

Some may be internal. Document only what a user would call, and list the rest in the report. Batch D owns `async.md`,
so it also takes `awaits?`.

### G. Integration and removal (orchestrator, after A to F)
- Check `site/nav.txt`: a "Web" chapter, a "Tools" chapter, and `embedding.md` in "Working with .NET".
- Add the wanted cross-links. Link `web.md` from `browser.md`; mention web and tools in `index.md`.
- `site/index.md`: add an "All pages" section that links every other page, with a line on what each covers, in the
  chapters and order of `site/nav.txt`. It is the way in for people and agents reading the Markdown on GitHub.
- Add a test in `tests/Lispish.Site.Tests` that fails when a page in `nav.txt` is missing from that section. Write it
  first and see it fail.
- `README.md`: link `site/index.md` as the documentation, readable without the website.
- `README.md`: replace every `docs/` link with the site page. These are lines 6, 17, 18 and 24 today.
- `src/Lispish/Evaluator.DefClass.cs`: its comment points to `docs/classes.md`; point it to `site/classes.md`.
- Once every section is accounted for, delete `docs/` and this plan.
- `git grep -n 'docs/'` finds no reference to the old folder.
- Run `pnpm test` and `pnpm site:build`, then look at each new or changed page in a browser.

## Done means

- Each `docs/` section and each name above is on the site, or listed as deliberately dropped.
- Runnable examples pass; `no-run` samples were run by hand.
- `site/index.md` links every page, and a test keeps it so.
- `docs/` is gone and `pnpm test` passes.
