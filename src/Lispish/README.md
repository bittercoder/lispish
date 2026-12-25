# Lispish

Lispish is a Lisp on .NET. This package is the `lispish` command: a REPL, a script runner and a formatter. It needs the
.NET 11 SDK to install.

The package isn't on NuGet.org yet. Download it from the
[GitHub release](https://github.com/bittercoder/lispish/releases) into a folder named `packages`, then install from that
folder. [Installing a release](https://bittercoder.github.io/lispish/installing.html) has the download commands.

```sh
dotnet tool install --global lispish --source ./packages
lispish repl         # the REPL
lispish hello.lsp    # run a file
lispish              # run the project.lsp here, or the REPL if there is none
lispish check        # report mistakes without running
lispish test         # run the tests in tests/
lispish upgrade      # move project.lsp to this version
```

The [documentation](https://bittercoder.github.io/lispish/) has the language and its libraries. To serve HTTP, install
`lispish-web`.
