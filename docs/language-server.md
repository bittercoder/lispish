# Language server

`lispish-lsp` is a [Language Server Protocol](https://microsoft.github.io/language-server-protocol/) server for
Lispish. It talks over standard input and output, so any editor or coding agent that can launch an LSP server can use it.

## What it does

| Request | Behaviour |
| --- | --- |
| diagnostics | Parse errors, with the parser's hint, as the document changes |
| `textDocument/formatting` | The same layout as `lispish fmt` |
| `textDocument/documentSymbol` | Top-level `define`, `defmacro`, `defrecord`, `defclass`, `definterface`, `defgeneric`, `defmethod`, `defprotocol` and `defexception` |
| `textDocument/definition` | From a name to its top-level definition in the same document |
| `textDocument/hover` | The definition's first line, or the kind and parameters of a built-in |
| `textDocument/completion` | Built-in names, .NET types and members, and the document's own definitions |

Documents are synchronised whole. While text does not parse, symbols and definitions are empty, but completion keeps
offering the names the document defined when it last parsed.

## Running it

```sh
dotnet run --project src/Lispish.LanguageServer
```

or publish it and put `lispish-lsp` on your `PATH`:

```sh
dotnet publish src/Lispish.LanguageServer -c Release -o ~/.local/bin/lispish-lsp-dist
```

## VS Code

`editors/vscode` is a small extension: a grammar, bracket and comment settings, and a client that starts the server.

```sh
cd editors/vscode
npm install
code --extensionDevelopmentPath=.
```

The `lispish.server.command` and `lispish.server.args` settings say how to start the server. From a source checkout:

```json
{
  "lispish.server.command": "dotnet",
  "lispish.server.args": ["run", "--project", "/path/to/lispish/src/Lispish.LanguageServer", "--no-launch-profile"]
}
```

## Other editors and coding agents

Point the client at the `lispish-lsp` command, with `.lsp` files as language `lispish`. For Neovim:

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

## Tests

```sh
dotnet test tests/Lispish.LanguageServer.Tests
```

They run the server in-process, over in-memory streams.
