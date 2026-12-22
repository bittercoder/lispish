# Editor setup

`lispish-lsp` is a language server for Lispish. It speaks the
[Language Server Protocol](https://microsoft.github.io/language-server-protocol/) over standard input and output, so
any editor or coding agent that can start such a server can use it. See
[what it does](editor-features.md).

## Installing the server

You build it from a [source checkout](getting-started.md) with the same .NET SDK. Publish it to a folder and put that
folder on your `PATH`:

```sh
dotnet publish src/Lispish.LanguageServer -c Release -o ~/.local/bin/lispish-lsp-dist
export PATH="$HOME/.local/bin/lispish-lsp-dist:$PATH"
```

Add the second line to your shell's profile to keep it. Publish again after you update the checkout.

You can also run it without publishing, with `dotnet run --project src/Lispish.LanguageServer`. It then waits for an
editor to talk to it.

## VS Code

The extension in `editors/vscode` colors code, matches brackets, starts the server,
[debugs](debugging.md) and [shows running flows](live-flows.md). It isn't in the Marketplace, so run VS Code with it
from the checkout:

```sh
cd editors/vscode
npm install
code --extensionDevelopmentPath="$PWD"
```

The extension starts `lispish-lsp`. An editor that wasn't started from a shell may not have your `PATH`. In that case,
give the full path in the `lispish.server.command` setting. To run the server from the checkout instead:

```json
{
  "lispish.server.command": "dotnet",
  "lispish.server.args": ["run", "--project", "/path/to/lispish/src/Lispish.LanguageServer", "--no-launch-profile"]
}
```

After you change either setting, run **Lispish: Restart Language Server** from the command palette.

## Other editors and coding agents

Point your client at the `lispish-lsp` command, with `.lsp` files as language `lispish`. For Neovim 0.11 or later:

```lua
vim.lsp.config("lispish", {
  cmd = { "lispish-lsp" },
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
