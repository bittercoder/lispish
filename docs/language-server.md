# Language server

`lispish-lsp` is a [Language Server Protocol](https://microsoft.github.io/language-server-protocol/) server for
Lispish. It talks over standard input and output, so any editor or coding agent that can launch an LSP server can use it.

## What it does

| Request | Behaviour |
| --- | --- |
| diagnostics | Parse errors, with the parser's hint, as the document changes |
| `textDocument/formatting` | The same layout as `lispish fmt` |
| `textDocument/documentSymbol` | Top-level `define`, `defmacro`, `defrecord`, `defclass`, `definterface`, `defgeneric`, `defmethod`, `defprotocol` and `defexception` |
| `textDocument/definition` | From a name to its binding (a parameter, `let`, `catch`, `using`, loop or inner `define` name) or its top-level definition in the same document |
| `textDocument/references` | Every use of the name under the cursor that means the same binding, with or without its declaration |
| `textDocument/documentHighlight` | The same places, with the declaration marked as a write |
| `textDocument/prepareRename`, `textDocument/rename` | Rename a local within its scope, or a global everywhere it is not shadowed, in the one document |
| `textDocument/hover` | The definition's first line, or the kind and parameters of a built-in |
| `textDocument/completion` | Built-in names, .NET types and members, and the document's own definitions |

References, highlights and definitions respect scope. The binding forms understood are `lambda`, `async-lambda`, `=>`,
`define` and `define-async` (parameters, and inner definitions, which can be used before they are written), `defmacro`
(parameters, seen inside unquotes), `defmethod` (parameters and their types), `let` (each name sees the ones before it,
and a function bound to a name sees its own), `using`, `if-let`, `when-let`, `doseq`, `dotimes`, `catch`, `extend`
methods, and the methods, constructors, static methods and property accessors of `defclass` and `reify`. Quoted
text is not code, so quoted names are not found, but what is unquoted in a quasiquote is. A name that no binding in the
document introduces is a global, found wherever it is written outside the scope of a local of the same name.
Qualified names (`module/name`) and .NET members (`Type:Member`) are not followed.

Rename refuses, with a message, anything that is not a name defined in the document: built-ins and special forms,
keywords, literals, `Type:Member` and `module/name`. The new name must read back as one plain symbol and not be a
built-in. The edit is tried on a copy and read again, and it is refused if any place would then mean something
different: a name already bound in the scope, a new name that would capture a use of another binding, or one that
would be captured by a local between a use and its binding. Edits are returned as `changes` for the document.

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
