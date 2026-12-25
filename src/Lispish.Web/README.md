# lispish-web

`lispish-web` runs [Lispish](https://github.com/bittercoder/lispish) programs that serve HTTP, on ASP.NET Core. It needs
the .NET 11 SDK to install.

The package isn't on NuGet.org yet. Download it from the
[GitHub release](https://github.com/bittercoder/lispish/releases) into a folder named `packages`, then install from that
folder. [Installing a release](https://bittercoder.github.io/lispish/installing.html) has the download commands.

```sh
dotnet tool install --global lispish-web --source ./packages
lispish-web server.lsp
lispish-web          # run the project.lsp here
```

[Serving HTTP](https://bittercoder.github.io/lispish/web.html) shows how to write `server.lsp`.
