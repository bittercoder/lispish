# Installing a release

A release of Lispish is two .NET tools and two container images. `lispish` is the REPL, script runner and formatter.
`lispish-web` runs programs that [serve HTTP](web.md).

To install the tools, you need the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). The packages aren't
on NuGet.org, because publishing there isn't set up yet. Install them from the files on the
[GitHub release](https://github.com/bittercoder/lispish/releases), or use the [container images](#container-images).

## Installing the tools

Download both packages into a folder named `packages`, then install from that folder:

```sh
curl -fLO --create-dirs --output-dir packages https://github.com/bittercoder/lispish/releases/download/v0.2.1/lispish.0.2.1.nupkg
curl -fLO --create-dirs --output-dir packages https://github.com/bittercoder/lispish/releases/download/v0.2.1/lispish-web.0.2.1.nupkg
dotnet tool install --global lispish --source ./packages
dotnet tool install --global lispish-web --source ./packages
```

Without `--source`, the install fails with `lispish is not found in NuGet feeds`. With the .NET 10 SDK, it fails with
`Settings file 'DotnetToolSettings.xml' was not found in the package`.

For another release, replace `0.2.1` in both URLs. Each URL has it twice. For a prerelease, such as `0.2.0-rc.1`, also
add `--prerelease` to both install commands.

## The tools

`lispish hello.lsp Ada` runs a file, and `lispish repl` starts the REPL. `lispish-web server.lsp` runs a program that
serves HTTP. In a folder with a [`project.lsp`](projects.md), either command with no arguments runs the project.
`lispish --version` prints the version you have.

To run Lispish without a release, [run it from its source](getting-started.md#installing).

## Container images

Both images are on GitHub's container registry, for x64 and Arm.

| Image | Built on | Use it to |
| --- | --- | --- |
| `ghcr.io/bittercoder/lispish` | the .NET SDK | build and check a program |
| `ghcr.io/bittercoder/lispish-web` | the ASP.NET Core runtime | run a program that serves HTTP |

Both start in `/app`, and their arguments go to the tool. To run a file in the current folder:

```sh
docker run --rm -v "$PWD:/app" ghcr.io/bittercoder/lispish:0.2 hello.lsp
```

A release `1.2.3` is tagged `1.2.3`, `1.2` and `1`. The shorter tags move to newer releases. A prerelease only has its
own tag, and there's no `latest` tag.

## A web program in a container

[`lispish new web`](projects.md#starting-a-project) writes these files for you. To do it by hand, make your program a [project](projects.md), restore it in the `lispish` image and copy it into `lispish-web`:

```dockerfile
FROM ghcr.io/bittercoder/lispish:0.2 AS build
COPY project.lsp lispish.lock.jso[n] ./
RUN lispish restore --locked
COPY . .

FROM ghcr.io/bittercoder/lispish-web:0.2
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
  (get "/hello/{name}" ((name string)) string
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
