# Installing a release

A release of Lispish is two .NET tools and two container images. `lispish` is the REPL, script runner and formatter.
`lispish-web` runs programs that [serve HTTP](web.md).

```sh
dotnet tool install --global lispish
dotnet tool install --global lispish-web
```

Installing them needs the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). To run Lispish without a
release, [run it from its source](getting-started.md#installing).

## The tools

`lispish hello.lsp Ada` runs a file, and `lispish repl` starts the REPL. `lispish-web server.lsp` runs a program that
serves HTTP. In a folder with a [`project.lsp`](projects.md), either command with no arguments runs the project. `lispish --version` prints the version you have.

The commands above get the tools from NuGet.org. A release is only pushed there if the project had a NuGet key when it
was made.

Each [GitHub release](https://github.com/bittercoder/lispish/releases) also has both packages attached. Download them
into a folder and install from it:

```sh
dotnet tool install --global lispish --source ./packages
```

For a prerelease, such as `0.2.0-rc.1`, add `--prerelease` to either command.

## Container images

Both images are on GitHub's container registry, for x64 and Arm.

| Image | Built on | Use it to |
| --- | --- | --- |
| `ghcr.io/bittercoder/lispish` | the .NET SDK | build and check a program |
| `ghcr.io/bittercoder/lispish-web` | the ASP.NET Core runtime | run a program that serves HTTP |

Both start in `/app`, and their arguments go to the tool. To run a file in the current folder:

```sh
docker run --rm -v "$PWD:/app" ghcr.io/bittercoder/lispish:0.1 hello.lsp
```

A release `1.2.3` is tagged `1.2.3`, `1.2` and `1`. The shorter tags move to newer releases. A prerelease only has its
own tag, and there's no `latest` tag.

## A web program in a container

Copy your program into `/app` and name the file to run:

```dockerfile
FROM ghcr.io/bittercoder/lispish:0.1 AS build
COPY . .
RUN lispish fmt --check .

FROM ghcr.io/bittercoder/lispish-web:0.1
COPY --from=build /app .
CMD ["server.lsp"]
```

The image sets `ASPNETCORE_HTTP_PORTS` to 8080, so `(serve)` listens on that port on every address:

```lisp no-run
(defendpoints HelloEndpoints
  (get "/hello/{name}" ((name string)) string
    (System.String:Concat "Hello " name)))

(serve)
```

A program that passes `:urls` listens there instead. In a container, `localhost` can't be reached from outside.

```sh
docker build -t hello .
docker run --rm -p 8080:8080 hello
```

The program runs as a user that can't write to `/app`. The `lispish-web` image has no .NET SDK, so a program that uses
the `package` form can't run in it.
