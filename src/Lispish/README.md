# Lispish

Lispish is a Lisp on .NET. This package is the `lispish` command: a REPL, a script runner and a formatter. It needs the
.NET 11 SDK to install.

```sh
dotnet tool install --global lispish
lispish              # the REPL
lispish hello.lsp    # run a file
```

The [documentation](https://bittercoder.github.io/lispish/) has the language and its libraries. To serve HTTP, install
`lispish-web`.
