# Installing a release

A release of Lispish is two .NET tools and two container images. `lispish` is the REPL, script runner and formatter. After 0.5.2 it also has the
[language server](editor-setup.md) and the [debugger](debugging.md).
`lispish-web` runs programs that [serve HTTP](web.md). Releases from 0.4.0 also publish `lispish.abstractions`, the
library that [an extension](extensions.md#the-package) references.

To install the tools, you need the SDK for [.NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) or
[.NET 11](https://dotnet.microsoft.com/download/dotnet/11.0). Releases up to 0.6.2 need .NET 11. Both tools are on
NuGet.org, as [`lispish`](https://www.nuget.org/packages/lispish) and
[`lispish-web`](https://www.nuget.org/packages/lispish-web). To run them without an SDK, use the
[container images](#container-images).

## Installing the tools

```sh
dotnet tool install --global lispish
dotnet tool install --global lispish-web
```

Releases after 0.5.0 have a package of each tool for each platform, such as `lispish.linux-x64`. The code in it is
compiled ahead of time, so the tool starts faster. The install picks the one for your machine, so copy those packages
too if you keep a feed of your own.

The SDK installs the build for its own version of .NET. The .NET 10 build can't define a
[union of .NET types](union-types.md) or a [closed class](closed-classes.md).

With the .NET 10 SDK, installing 0.6.2 or earlier fails with
`Settings file 'DotnetToolSettings.xml' was not found in the package`.

To install a particular release, add `--version` and its number to each command. A prerelease needs `--version` or
`--prerelease`.

## The tools

`lispish hello.lsp Ada` runs a file, and `lispish repl` starts the REPL. `lispish-web server.lsp` runs a program that
serves HTTP. In a folder with a [`project.lsp`](projects.md), either command with no arguments runs the project.
`lispish --version` prints the version you have. Your editor runs `lispish lsp` and
`lispish dap`.

To run Lispish without a release, [run it from its source](getting-started.md#installing).

## Container images

Both images are on GitHub's container registry, for x64 and Arm.

| Image | Built on | Use it to |
| --- | --- | --- |
| `ghcr.io/bittercoder/lispish` | the .NET SDK | build and check a program |
| `ghcr.io/bittercoder/lispish-web` | the ASP.NET Core runtime | run a program that serves HTTP |

Both start in `/app`, and their arguments go to the tool. To run a file in the current folder:

```sh
docker run --rm -v "$PWD:/app" ghcr.io/bittercoder/lispish:{{series}} hello.lsp
```

A release `1.2.3` is tagged `1.2.3`, `1.2` and `1`. The shorter tags move to newer releases. A prerelease only has its
own tag, and there's no `latest` tag.

The images run on .NET 11. New in 0.6.6, each tag also has a .NET 10 version that ends in `-net10.0`, such as
`lispish:{{series}}-net10.0`. Use the same ending on both images of a Dockerfile. The .NET 10 images can't define a
[union of .NET types](union-types.md) or a [closed class](closed-classes.md).

## A web program in a container

[`lispish new web`](projects.md#starting-a-project) writes these files for you. To do it by hand, make your program a [project](projects.md), restore it in the `lispish` image and copy it into `lispish-web`:

```dockerfile
FROM ghcr.io/bittercoder/lispish:{{series}} AS build
COPY project.lsp lispish.lock.jso[n] ./
RUN lispish restore --locked
COPY . .

FROM ghcr.io/bittercoder/lispish-web:{{series}}
COPY --from=build /app .
```

[`lispish restore`](projects.md#restoring) puts the project's NuGet packages in the folder, so the second image needs no
SDK. Run `lispish restore` once yourself and commit `lispish.lock.json`. With `--locked`, the build fails if that file is
missing or out of date.

A project with no `:packages` has no lock file, and builds with the same Dockerfile. `lispish.lock.jso[n]` is a pattern,
so `COPY` doesn't fail when nothing matches it.

Restoring comes before the rest of the program is copied, so Docker only restores again when one of those two files
changes. If you have a `nuget.config`, copy it with them. Keep a folder you restored on your own machine out of the
image with a `.dockerignore` file:

```text
.lispish/
```

The two images can be for different processors. The folder holds the native libraries that your packages have for each
platform, such as x64 and Arm Linux.

The image sets `ASPNETCORE_HTTP_PORTS` to 8080, so `(serve)` listens on that port on every address:

```lisp no-run
(defendpoints HelloEndpoints
  (get "/hello/{name}" [(name string)] string
    (System.String:Concat "Hello " name)))

(serve)
```

A program that passes `:urls` listens there instead. In a container, `localhost` can't be reached from outside.

```sh
docker build -t hello .
docker run --rm -p 8080:8080 hello
```

The program runs as a user that can't write to `/app`. To run a file that isn't a project, name it with
`CMD ["server.lsp"]`. A `package` form in such a file can't work, as there's no SDK to restore with.
