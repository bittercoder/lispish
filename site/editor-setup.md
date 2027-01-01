# Editor setup

`lispish lsp` starts the Lispish language server. It speaks the
[Language Server Protocol](https://microsoft.github.io/language-server-protocol/) over standard input and output, so
any editor or coding agent that can start such a server can use it. See
[what it does](editor-features.md).

## Installing the server

The server is part of the `lispish` tool, which needs the .NET 10 or 11 SDK to install. Releases up to 0.6.2 need .NET 11.

```sh
dotnet tool install --global lispish
```

Releases up to 0.5.2 don't have `lispish lsp`. If you have one of those, run `dotnet tool update --global lispish`.

To run the server from a [source checkout](getting-started.md#installing), use
`dotnet run --project src/Lispish -- lsp`. It then waits for an editor to talk to it.

## VS Code

The Lispish extension colors code, matches brackets, starts the server, [debugs](debugging.md) and
[shows running flows](live-flows.md). Install it from the
[Marketplace](https://marketplace.visualstudio.com/items?itemName=bittercoder.lispish), from the Extensions view or
with the `code` command:

```sh
code --install-extension bittercoder.lispish
```

To build it from a checkout instead, you need Node 22 or later. The source is in `editors/vscode`.

```sh
cd editors/vscode
npm install
npm run package
```

This makes a `.vsix` file, such as `lispish-{{version}}.vsix`, numbered with the checkout's version of Lispish. Install it
with `code`, or with **Extensions: Install from VSIX...** in the command palette:

```sh
code --install-extension lispish-{{version}}.vsix
```

To try changes to the extension without installing it, build it and run VS Code with it from the folder:

```sh
npm run vscode:prepublish
code --extensionDevelopmentPath="$PWD"
```

The extension starts `lispish lsp`. If `lispish` isn't on the editor's `PATH`, the extension looks in
`~/.dotnet/tools`. If you installed it elsewhere, give the full path in the `lispish.server.command` setting. It tells
you to update a `lispish` older than 0.6.0.

To run the server from the checkout instead:

```json
{
  "lispish.server.command": "dotnet",
  "lispish.server.args": ["run", "--project", "/path/to/lispish/src/Lispish", "--no-launch-profile", "--", "lsp"]
}
```

After you change either setting, run **Lispish: Restart Language Server** from the command palette.

## Other editors and coding agents

Point your client at the command `lispish` with the argument `lsp`, with `.lsp` files as language `lispish`. For Neovim 0.11 or later:

```lua
vim.lsp.config("lispish", {
  cmd = { "lispish", "lsp" },
  filetypes = { "lispish" },
  root_markers = { ".git" },
})
vim.lsp.enable("lispish")
vim.filetype.add({ extension = { lsp = "lispish" } })
```

A client that reads a plugin manifest, such as a Claude Code LSP plugin, needs the same three facts: the command, the
`.lsp` extension and the language id `lispish`.

## Settings

| VS Code setting | Default | What it controls |
| --- | --- | --- |
| `lispish.inlayHints.enabled` | `true` | Parameter names before arguments |
| `lispish.diagnostics.severity` | `{}` | How serious each [kind of warning](editor-warnings.md) is |
| `lispish.flow.live` | `false` | The "Watch live" link above flows ([live flows](live-flows.md)) |
| `lispish.flow.autoOpen` | `true` | Opening the live panel when a debug session starts a flow |
| `lispish.flow.liveHints` | `true` | Counts, rates and queues beside flow stages |

Other clients send the server's settings as `initializationOptions` or as their `lispish` configuration section:

```json
{
  "inlayHints": { "enabled": true },
  "diagnostics": { "severity": { "wrong-arity": "error", "unused": "off" } },
  "flow": { "live": false }
}
```

A severity is `error`, `warning`, `information`, `hint` or `off`. Anything missing or not understood keeps its default.
Parse errors are always errors.
