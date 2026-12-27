# Lispish

Lispish is a Lisp on .NET. This package is the `lispish` command: a REPL, a script runner, a formatter, a language server
and a debugger. It needs
the .NET 10 or .NET 11 SDK to install.

```sh
dotnet tool install --global lispish
lispish repl         # the REPL
lispish hello.lsp    # run a file
lispish              # run the project.lsp here, or the REPL if there is none
lispish check        # report mistakes without running
lispish test         # run the tests in tests/
lispish upgrade      # move project.lsp to this version
lispish lsp          # the language server, which an editor runs
lispish dap          # the debug adapter, which an editor runs
```

The [documentation](https://bittercoder.github.io/lispish/) has the language and its libraries. To serve HTTP, install
`lispish-web`.
