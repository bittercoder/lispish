# Editor setup

`lispish-lsp` is a language server for Lispish. It talks over standard input and output by the
[Language Server Protocol](https://microsoft.github.io/language-server-protocol/), so any editor or coding agent that
can start such a server can use it.

## Installing the server

It is built from a [source checkout](getting-started.md), and needs the same .NET SDK. Publish it to a folder, and
put that folder on your `PATH`:

```sh
dotnet publish src/Lispish.LanguageServer -c Release -o ~/.local/bin/lispish-lsp-dist
export PATH="$HOME/.local/bin/lispish-lsp-dist:$PATH"
```

Add the second line to your shell's profile to keep it. Publish again after updating the checkout.

To run it without publishing, use `dotnet run --project src/Lispish.LanguageServer`. It then waits for an editor to
speak to it.

## VS Code

`editors/vscode` in the checkout is a small extension, which colours code, matches brackets and starts the server.
It is not in the Marketplace. Run VS Code with it from the checkout:

```sh
cd editors/vscode
npm install
code --extensionDevelopmentPath="$PWD"
```

The extension starts `lispish-lsp`. An editor that was not started from a shell may not have your `PATH`, so you can
give the full path in the `lispish.server.command` setting. To run the server from the checkout instead:

```json
{
  "lispish.server.command": "dotnet",
  "lispish.server.args": ["run", "--project", "/path/to/lispish/src/Lispish.LanguageServer", "--no-launch-profile"]
}
```

After changing either, run **Lispish: Restart Language Server** from the command palette.

## Debugging

The VS Code extension also debugs: set a breakpoint in a `.lsp` file and press F5. See [debugging](debugging.md).

## Watching flows live

The extension has one panel, **Lispish Flows**, that shows a running [flow](flows.md) as its graph with the live state on
it: each node coloured by its state (idle, running, blocked, failed, done) with a badge of busy and total workers, each
edge labelled `depth/cap` and coloured by how full it is (dashes move along an edge while items pass), the failing node
outlined, and a banner when the flow is stuck (the bottleneck and why) or has ended. Hover a node for its counts, rate and
last error; click it to go to where it is written and to see its detail beside the graph. A picker chooses the flow, as
the panel shows one at a time, and the toolbar has **Pause**, **Resume**, **Drain** and **Stop**, which are disabled when
the source cannot control the flow (for a service, when it was not started with `:flows-control`).

The panel draws the structure once, and each new state only changes the classes and labels of the nodes and edges that
differ, so a flow of hundreds of nodes updates four times a second without being drawn again. It draws again only when the
graph itself changes.

It has two sources, and works with either or both:

- **A debug session.** When a Lispish debug session starts a flow, the panel opens by itself (turn that off with
  `lispish.flow.autoOpen`) and follows it, also while the program is stopped at a breakpoint. **Lispish: Show Live Flows**
  opens it by hand, and **Lispish: Show running flows** picks a flow of the session.
- **A service.** **Lispish: Attach to flows endpoint...** asks for the address of a service that serves the
  [flow endpoints](web.md#watching-flows) (for example `http://127.0.0.1:5000`) and a bearer token, if it needs one. The
  token is kept in VS Code's secret storage, per address. The panel reads the stream of events with `fetch`, because a
  browser's `EventSource` cannot send an `Authorization` header, and connects again, waiting longer each time up to 15
  seconds, if the stream drops. **Lispish: Detach from flows endpoint** stops and forgets the token.

With `lispish.flow.live` on, each `flow` and `pipeline` form has a **Watch live** lens, which shows the running flow of that
name. While a flow is shown, a hint at the end of the line of each of its stages says what has passed through and how full
its queue is, as `in 12.4k · 410/s · q 47/50` (turn them off with `lispish.flow.liveHints`; they update at most twice a
second).

To try it, open `examples/flows/live-demo.lsp` and press F5: it runs for about half a minute, with a slow stage that fills
the queue before it and a check that fails on every seventh order. Or serve it with the endpoints on, and attach.

The panel patches the drawing that Mermaid made, so it depends on the shape of Mermaid's output. That has been checked against the
real Mermaid that the site vendors (13.0.0), drawn in headless Chrome: a node, an edge (its line and arrowhead) and an edge label
are each a `g` with a `data-id` (`n_route`, `L_n_route_n_all_0`, the last number counting the edges between the same two
nodes), nodes have no `id`, an edge has a label only where the text gives one (the panel adds one for the others), and the colours
of a node's class are baked into its shapes when it is drawn, so the panel writes them again when the state changes. The drawn SVG
of four flows (ports, a buffer that slides, a subflow, a snapshot and a plain definition) is kept in
`editors/vscode/test/fixtures`, and the tests run the patcher against it without a browser. After updating Mermaid or
changing `scripts/flows.lsp`, run `node editors/vscode/scripts/render-fixtures.mjs` to draw them again (it needs Chrome or
Chromium and `playwright-core`; set `CHROME_PATH` and `PLAYWRIGHT_CORE` if they are not found), and `pnpm run test:panel-dom` to
draw, patch and read back the colours and label texts in the browser (it skips when there is none). If a drawing has none of the
nodes the panel expects, the panel says so and shows the state as tables instead.

What is tested without VS Code is the logic: the normalising of the two sources' data, the mapping of states to classes and
labels, the patching of a drawing (against a stand-in for the DOM, which counts writes, with a 200-node flow), the stream
parser and its reconnecting, the hints' text and placement, and the extension's wiring against a stand-in for the `vscode`
module. How it looks and behaves in a real VS Code (the drawing in Mermaid's real SVG, the hover, clicks, the webview and the
inlay hints) is checked by hand with the steps above.

## Other editors and coding agents

Point the client at the `lispish-lsp` command, with `.lsp` files as language `lispish`. For Neovim 0.11 or later:

```lua
vim.lsp.config("lispish", {
  cmd = { "lispish-lsp" },
  filetypes = { "lispish" },
  root_markers = { ".git" },
})
vim.lsp.enable("lispish")
vim.filetype.add({ extension = { lsp = "lispish" } })
```

Clients that read a plugin manifest, such as Claude Code's LSP plugins, need the same three facts: the command,
the `.lsp` extension, and the language id `lispish`.

## What you get

What you see depends on which of these your editor supports.

### Writing

- **Problems** as you type: parse errors, with a hint, and [warnings](editor-warnings.md) about names, calls and
  .NET types.
- **Completion** of built-in names, .NET types and members, your own definitions, `alias/` for what a module
  exports, the static members of classes you define (`Class:`), the names that the forms around the cursor bind
  (parameters, `let` names, loop variables), and keywords (`:refer`, `:implements` and the like). Names closest to the
  cursor come first, each has a kind, and the chosen item shows its signature and documentation.
- **Parameter help** for the function being called, shown after a space or `(`, with the parameter you are on marked.
  It covers special forms (`if`, `let`, `try`...) and the forms inside `defclass`, `definterface` and `reify` too,
  and a form with two ways of being written, such as `define`, shows both, the one that fits first. A function held
  in a parameter or `let` has none.
- **Types** are what is suggested where one is written (the type of a `property`, a method's return type or parameter
  types, `new`, `cast`...), until you start a call with `(`.
- **Class bodies** list the forms that can be written there (`property`, `method`, `static`, `constructor`, `event`,
  `:extends`, `:implements`, `:attributes`) when you type `(`, and the parameters of a method are completed in its body.
- **Parameter names** written before the arguments of calls to known functions. They are left out where the argument
  has the same name, and for `& rest` parameters.
- **Colouring** that tells functions, macros, variables, parameters and types apart, if your colour theme does.

### Reading

- **Hover** shows a definition's first line, or the kind and parameters of a built-in.
- **Go to definition**, **find references** and highlighting of the name under the cursor. They respect scope: a
  local and a global of the same name are told apart. Quoted text is not searched, and .NET members are not followed.
- **Outline** of the definitions in a file, and **symbol search** across the workspace, which finds names containing
  the letters you type, in order.
- **Reference counts** above definitions. In VS Code, click one to list them.
- **Call hierarchy**: what calls a function, macro, method or record constructor, and what it calls.
- **Folding** of lists, strings and comments, and **expand selection** outwards through the brackets.
- **Flows**: above each [`flow` or `pipeline`](flows.md#in-the-editor) form, a lens that shows its graph (in VS Code,
  beside the editor, and a click on a node goes to its clause), problems in the wiring, and hover, definition and
  completion for node ids. Any client can ask for the graph with the request `lispish/flowGraph`, described below.

### Changing

- **Format** a document or a selection, laid out as by [`lispish fmt`](formatter.md). Formatting a selection formats
  the whole top-level forms that it touches.
- **Format as you type** indents each new line, and formats a top-level form when you close it. In VS Code, turn on
  `editor.formatOnType`.
- **Rename** a local within its scope, or a global wherever it is used, including the export list and the files that
  import it. A rename that would change what some code means is refused, as is one of a built-in, keyword, literal
  or .NET name, or of a name a module does not export.
- **Quick fixes**: add a missing `)`, remove a stray one, close a string or block comment, and add a definition to a
  module's export list. The place chosen for a missing bracket or quote is a guess, so check it.

While a file does not parse, the outline and definitions are unavailable, but completion still offers the names it
had when it last parsed, and parameter help, folding and selection still work.

## Workspaces and modules

The server reads every `.lsp` file in the folders you open, except those under `bin`, `obj`, `node_modules` and
`.git`. An open file is read as it is in the editor, and a file that does not parse is left out.

Names are followed between files as [modules](modules.md) use them: through export lists, `require` with `:as`,
`:refer` and `:rename`, names that a module exports again, and `load` of a literal path. A `require` or `load` inside
a function or `let` is not followed from the rest of the file. Where one is under a condition, such as `if`, every
branch is followed.

A name that you import under a `:rename` belongs to your file: renaming it changes your file, and the files that
import it from there, but not the module it came from.

## Settings

| VS Code setting | Default | |
| --- | --- | --- |
| `lispish.inlayHints.enabled` | `true` | Whether to show parameter names before arguments |
| `lispish.diagnostics.severity` | `{}` | How serious each [kind of warning](editor-warnings.md) is, and `flow` for the problems of [flows](flows.md#in-the-editor) |
| `lispish.flow.live` | `false` | Whether to offer "Watch live" above flows, which shows the running flow of that name in the [live panel](#watching-flows-live) |
| `lispish.flow.autoOpen` | `true` | Whether the live panel opens when a debug session starts a flow |
| `lispish.flow.liveHints` | `true` | Whether to show count, rate and queue beside the stages of the flow in the live panel |

Other clients send the same settings, as `initializationOptions` or as their `lispish` configuration section:

```json
{
  "inlayHints": { "enabled": true },
  "diagnostics": { "severity": { "wrong-arity": "error", "unused": "off" } }
}
```

A severity is `error`, `warning`, `information`, `hint` or `off`. Anything missing or not understood keeps its
default. Parse errors are always errors.

## The flow graph request

`lispish/flowGraph` is a request of this server's own, for clients that draw flows. Its parameters are the
`textDocument`, and which form: a `position` inside it, or an `index` among the document's `flow` and `pipeline` forms
(the first by default), with an optional `name` that picks the form of that name nearest the index. The answer is null
when there is no such form, and otherwise:

```text
{ name, kind: "flow" | "pipeline", index, range, nameRange,
  nodes: [{ id, kind, op, label, detail, range, idRange, in: [ids] }],
  edges: [{ from, to, port, into, buffer, overflow, label, range }],
  problems: [{ code, message, severity, range }],
  mermaid: "flowchart LR ...",
  mermaidIds: { id: mermaid-id } }
```

`mermaid` is the text that `flow/->mermaid` gives for the same flow, and `mermaidIds` says which Mermaid node each id
is drawn as. The server also publishes the problems as ordinary diagnostics, with the codes `flow-unbound-input`,
`flow-duplicate-id`, `flow-input-arity`, `flow-unread-output` and so on.
