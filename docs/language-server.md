# Language server

`lispish-lsp` is a [Language Server Protocol](https://microsoft.github.io/language-server-protocol/) server for
Lispish. It talks over standard input and output, so any editor or coding agent that can launch an LSP server can use it.

## What it does

| Request | Behaviour |
| --- | --- |
| diagnostics | Parse errors, with the parser's hint, as the document changes. When the text parses, also warnings for undefined names (`undefined-symbol`), calls with the wrong number of arguments (`wrong-arity`), and .NET types or static members that do not exist (`unknown-type`, `unknown-member`), and hints tagged Unnecessary for unused locals and unused private definitions (`unused`) |
| `textDocument/formatting` | The same layout as `lispish fmt` |
| `textDocument/documentSymbol` | Top-level `define`, `defmacro`, `defrecord`, `defclass`, `definterface`, `defgeneric`, `defmethod`, `defprotocol` and `defexception` |
| `textDocument/definition` | From a name to its binding (a parameter, `let`, `catch`, `using`, loop or inner `define` name) or its top-level definition in the same document |
| `textDocument/references` | Every use of the name under the cursor that means the same binding, with or without its declaration |
| `textDocument/documentHighlight` | The same places, with the declaration marked as a write |
| `textDocument/prepareRename`, `textDocument/rename` | Rename a local within its scope, or a global everywhere it is not shadowed, in the one document |
| `workspace/symbol` | Definitions in every workspace file whose name contains the query's letters in order, ignoring case |
| `textDocument/hover` | The definition's first line, or the kind and parameters of a built-in |
| `textDocument/completion`, `completionItem/resolve` | Built-in names, .NET types and members, and the document's own definitions; the detail and documentation of an item are filled in when resolved |
| `textDocument/signatureHelp` | The parameters of the function being called, with the one under the cursor active; triggered by a space or `(` |
| `textDocument/inlayHint` | The parameter name before each argument of a call to a known function (defined in the document, imported, an inner `define`, or a built-in written with its parameters); none where the argument is a symbol of the same name, for `& rest` parameters, or in the clauses of `cond` and `->` (a `case` result is hinted; its tested values are data) |
| `textDocument/codeLens`, `codeLens/resolve` | A lens on each top-level definition (not on methods; the `defmethod` name is not counted as a use of its generic function), counted when the client resolves it: "N references" across the workspace (uses only, not the definition, export list or `require`); clicking runs `lispish.showReferences`, which the VS Code extension maps to the peek view |
| `textDocument/prepareCallHierarchy`, `callHierarchy/incomingCalls`, `callHierarchy/outgoingCalls` | For functions, macros and record constructors defined in the workspace, and the methods of generic functions (a method is a caller of what its body mentions, and each definition of a redefined name has its own calls): who mentions it (grouped by the top-level definition they are in) and which workspace functions it mentions |
| `textDocument/foldingRange` | Multi-line lists, strings and block comments, and runs of `;` comment lines |
| `textDocument/selectionRange` | Grows from the atom or string through each enclosing list and its contents |
| `textDocument/rangeFormatting` | Formats the complete top-level forms the range touches, returning one minimal edit |
| `textDocument/onTypeFormatting` | After a newline, indents the new line as the formatter would lay out the form around it (completed with a placeholder, and closed if open); after the `)` that closes a top-level form, formats that form. Nothing inside a string or comment, where the cursor is not at the start of the line's text, or where the form does not parse once completed |
| `textDocument/codeAction` | Quick fixes: insert a missing `)` (where the parser's indentation hint puts it, else at the end), remove a stray `)`, close an unterminated string (with a `"` at the end of the line it opens on, as a string may run over lines, so this is a guess) or block comment (with `|#` at the end), add a definition to a module's export list; and "Format this form" |
| `textDocument/semanticTokens/full`, `/range` | Function, macro, variable, parameter, type, keyword, string, number, comment and property tokens |

Signature help finds the callee as a definition in the document, an import from another workspace file, or a built-in
(whatever hover can show parameters for). The built-ins that C# defines take their parameters from the `builtin-signatures` list at the end of `core.lsp`; one missing from that list has no signature help. A name bound locally (a parameter or `let`) has none. The active parameter is
the argument position, and stays on a `& rest` parameter. Folding, selection and signature help read the brackets
directly, so they work while the text does not yet parse. Range formatting leaves alone a form that is not closed.

Semantic tokens use the resolver: a local is a `variable` or, if bound by a parameter list, a `parameter`; a global is
what it is defined as (a function, `macro`, `type` for records, classes and interfaces, or `variable`) in this document or
an imported file, else what the language knows it as. Special forms are `keyword`, as are `nil`, `true` and `false`;
`:keywords` are `property`. A name where it is defined carries the `declaration` modifier, and built-ins carry
`defaultLibrary`. If the text does not parse, only the strings, numbers, comments and keywords are told, plus a guess at
function names. A `Type:Member` name is a `type` token and a member token, a `function` if the name is called, else a `property`; this is read from the text, so it works while it does not parse, and does not check that the member exists.

References, highlights and definitions respect scope. The binding forms understood are `lambda`, `async-lambda`, `=>`,
`define` and `define-async` (parameters, and inner definitions, which can be used before they are written), `defmacro`
(parameters, seen inside unquotes), `defmethod` (parameters and their types), `let` (each name sees the ones before it,
and a function bound to a name sees its own), `using`, `if-let`, `when-let`, `doseq`, `dotimes`, `catch`, `extend`
methods, and the methods, constructors, static methods and property accessors of `defclass` and `reify`. Quoted
text is not code, so quoted names are not found, but what is unquoted in a quasiquote is. A name that no binding in the
document introduces is a global, found wherever it is written outside the scope of a local of the same name.
.NET members (`Type:Member`) are not followed.

### Diagnostics beyond parse errors

These are conservative, so a quiet document is not proof that every name is defined. A name is reported only if it is not
a local, not defined in the document, not brought in by `require`, and not known to the language (built-ins, special
forms, core macros). Never reported as undefined: `Type:Member`, `alias/name`, dotted and capitalised names (taken to be .NET types; see below),
names inside quoted data, the names of members and types written in `defclass`, `definterface` and `reify` (a member's
name, its kind such as `method`, its types, the event of `raise-event`), string interpolation, or what is inside a macro call that cannot be followed (see below). Names made
from a record or class name (`make-point`, `point-x`) count as defined. `import` is understood: `(import Type :as name)` and `(import (Namespace Type...))` make those names known wherever they are
written, and `(import Namespace)` brings in no name. A `require` that cannot be found still lets its `:refer` names and
`alias/` names be known; only a plain `(require name)` of a missing file, or a `load` that is not followed, brings in names
that cannot be known, and then undefined names are not reported. The names that the lispish-web host adds (`defendpoints`,
`service`, `serve`, `ok` and the others of `web.lsp`) are known where the host is in use, that is when a file of the workspace has a
`defendpoints` form or requires or loads `web.lsp`; elsewhere words such as `text`, `status` or `ok` are undefined like any
other. The web macros are not looked into.

A user's macro is followed when its whole body is one quasiquoted template that unquotes only its own parameters (`,x`, and
`,@rest` for the `& rest` parameter), as in `(defmacro my-let1 (n v & body) `(let (,n ,v) ,@body))`. Its call is replaced,
in a copy of the document, by the template with the arguments written in (macros that expand to macros are followed, up to
eight times over), and the checks run on the copy, so an argument sees what the template binds, and a name the macro
defines at the top level (`(defmacro defconst (n v) `(define ,n ,v))`) is known. A problem inside an argument is reported
where the argument is written; one in the template is the macro's own and is not reported. A macro is not followed when its
body is computed or has a docstring, its template quotes, nests a quasiquote or unquotes anything but a parameter, it is
defined twice, or the call has a quoted or spliced argument or the wrong number of arguments. What is inside such a call is
not checked, and a top-level call of such a macro, which may define any name, turns the `undefined-symbol` check off for the
file. Macros of the language and of the web host are looked into only if the resolver understands them (`when`, `unless`,
`case`, `->`, `doseq` and the like).

.NET names are judged only where that takes no code of the user's. A written type of the `System` namespaces
(`System.Math:Abs`, `(new System.Text.StringBuilder)`, `(cast System.Int32 x)`, a `catch` type) is looked up in the runtime the
server runs on: one that does not exist is `unknown-type`, and a `Type:Member` whose type has no public static member of that
name is `unknown-member` (a trailing `Attribute` may be left off, and `Member<T>` is looked up as `Member`). `Type:Member` on a
`defclass` of the workspace with no `:extends` is `unknown-member` unless it is one of the `static` members or a static member of
`object`. Everything else is left alone: a short name such as `Math` (an alias that a host may define, as lispish-web does for
`Results`), a type of any other namespace (the host may load its assembly), a generic type, and members of those. A server on a
newer runtime than the program's may know types that the program does not, and the reverse.

Arity is checked, and inlay hints name parameters, for calls to a name that is written out with its parameters (in the
document, imported, or an inner `define`):

- a function made with `define`; a function defined more than once (the evaluator keeps the last, and a call may run
  before or after each) is accepted if any definition takes that many arguments, and hinted from the one that does
- a generic function (`defgeneric` fixes the count, and every `defmethod` repeats it)
- a `defmacro` macro, whose call is matched against the macro's top-level parameters (a nested pattern counts as one
  argument); what is inside the call is checked if the macro can be followed, as above
- calls in the bodies of `defclass` and `reify` members (methods, constructors, static methods, property and event accessors, and
  the `(:args ...)` of a `reify`), which see the member's parameters and `this`
- a protocol function (`defprotocol`), by the parameters it is declared with; the bodies of `extend`, `defmethod` and the default
  methods of `definterface` are checked like any code, and the clauses of `extend` are not taken for calls
- a record: the constructor takes each field, and the predicate and accessors one argument (no hints for those)
- `(new Class argument...)` and `(Class:Member argument...)` for a `defclass` of the workspace: the written
  constructors, or with none the empty call and one that gives each stored property in turn; and the `static` members
  of that name. A class with `:extends` and no constructor of its own is not checked, nor is a static call on one, as
  the base class may add more. Instance members are not checked: the class of the object is not known from the text.

`& rest` makes the count open-ended. Calls with `,@` arguments, quoted lists, and lists that are clauses of `cond`,
`->` and similar, are skipped. The values a `case` tests are data, so they are neither names nor calls; its tested expression, results and default are checked. Unused locals exclude parameters. Unused private definitions are reported for
`define`, `defmacro` and `defrecord` names in a module that does not export them. A module with no export list (or an
empty one) exports nothing, as the evaluator links only the names the list gives, so all of its definitions are private;
a file that is not a module has all of its definitions global and none is reported. A definition named `main` is an entry point and is
never reported, nor is one that starts with `_`. The hint can be switched off with the `unused` severity setting (`"off"`, see Settings). Classes, interfaces and exceptions
(reachable from .NET code) and generic functions (called through their methods) are not reported, and a record counts as
used through its predicate and accessors. A name beginning with `_` is exempt.
When a file changes, the diagnostics of the open files that import it are published again.

## Workspace and modules

The server reads the workspace folders (or `rootUri`) given at initialize and indexes every `*.lsp` file under them,
skipping `bin`, `obj`, `node_modules` and `.git`. Open documents are used instead of what is on disk, and a closed one
goes back to its file. If the client supports it, the server registers for `workspace/didChangeWatchedFiles` and so
follows files that are created, changed or deleted, and it follows `workspace/didChangeWorkspaceFolders`. A file that
does not parse is left out of the index (an open document keeps what it last defined) and never stops a request.

Names are followed between files as the module system uses them. A module's export list and `(require ... :refer (...))`
(with `:rename`) and `alias/name` (from `:as`) lead to the defining file for definition, references, hover and rename.
`require` finds a file as the evaluator does: a name beside the file that asks, then in each folder above it; a string is
a path. References from a module include the files that import the name. Rename edits the definition, the export list,
the `:refer` and `:rename` lists and every use in importing files (`alias/name` has only the name part changed) and
returns edits for all of those files. A name that a file imports under a `:rename` is edited where it is written in the
`require` (the original name is not looked for elsewhere in the file), and its local name is left alone. The local name is
the importer's own: references and rename on it find its writings in that file (the `:rename` pair and every use) and change
only those, or also the files that import it if the file exports it again. Completion offers `alias/` followed by the module's exports, and the
referred names. Rename is checked in each file as it is for one, and refused if it would clash.

A `require` is also read inside `do`, `if`, `when`, `unless`, `and` and `or`, which keep the scope they are in. One inside
a function body, `let` or any other form that makes a scope binds its names there only, so it is not followed from the rest of the file.

A module may export a name it imported, as the evaluator lets it (the export list takes any name the module has
in scope). Definition, hover, references, rename and completion follow the name back to the file that defines it, and
forward through every module that re-exports it. When a re-exporter imports the name under a `:rename`, the local name is
its own, so renaming the original leaves it, and what imports it under that name, alone.

`(load "path")` with a literal path is followed too, in the places a `require` is. The evaluator looks for the file only beside
the one that asks (no search in folders above) and makes everything it defines global, so those names are known in the
loading file, and in whatever loads that file; a file loaded by a loaded file is followed. A loaded file that is a module is
an error in the evaluator and is ignored. A `load` that is not a literal path, or is inside a function, is not followed, and
the `undefined-symbol` check is switched off for a file that has one. `import` names .NET namespaces and types, never files,
so it does not take part in any of this.

A `require` or `load` under `if`, `when`, `unless`, `and` or `or` may not run, so which of
`(if windows (load "win.lsp") (load "unix.lsp"))` is taken is not known. The server follows every branch: definition,
references and rename reach both files, and the names of both count as known, so the `undefined-symbol` check can miss a
name that is only there on the branch not taken but never reports a name that a branch defines.

Rename refuses, with a message, anything that is not a name defined in the workspace: built-ins and special forms,
keywords, literals, `Type:Member` and `module/name` for a name the module does not export. The new name must read back as one plain symbol and not be a
built-in. The edit is tried on a copy and read again, and it is refused if any place would then mean something
different: a name already bound in the scope, a new name that would capture a use of another binding, or one that
would be captured by a local between a use and its binding. Edits are returned as `changes`, one entry for each file that changes.

Documents are synchronised incrementally (ranges in UTF-16 code units, several changes per notification applied in order; a change with no range replaces the whole text). While text does not parse, symbols and definitions are empty, but completion keeps
offering the names the document defined when it last parsed.

## Settings

Two things can be set: whether there are inlay hints, and how serious each kind of diagnostic is. The server takes them
as `initializationOptions`, in a `workspace/didChangeConfiguration` notification (as `settings.lispish`, or with no
settings, in which case a client that supports `workspace/configuration` is asked for its `lispish` section), and by
asking the client for that section after `initialized`. All have the same shape, and what is missing or not understood
keeps its default:

```json
{
  "inlayHints": { "enabled": true },
  "diagnostics": { "severity": { "wrong-arity": "error", "unused": "off" } }
}
```

A severity is `error`, `warning`, `information`, `hint` or `off`, for the codes `undefined-symbol`, `wrong-arity`,
`unknown-type`, `unknown-member` and `unused`. Parse errors are always errors. When settings change, the open documents'
diagnostics are published again, and a client that supports `workspace/inlayHint/refresh` is asked to refresh its hints.
The VS Code extension has the settings `lispish.inlayHints.enabled` and `lispish.diagnostics.severity`, and passes them on.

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
