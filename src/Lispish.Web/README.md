# lispish-web

`lispish-web` runs [Lispish](https://github.com/bittercoder/lispish) programs that serve HTTP, on ASP.NET Core. It needs
the .NET 10 or .NET 11 SDK to install.

```sh
dotnet tool install --global lispish-web
lispish-web server.lsp
lispish-web          # run the project.lsp here
```

[Serving HTTP](https://bittercoder.github.io/lispish/web.html) shows how to write `server.lsp`.
