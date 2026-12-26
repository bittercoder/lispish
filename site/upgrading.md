# Upgrading

`lispish upgrade` moves a [project](projects.md) to the version of Lispish you have installed. Update the tool, then
upgrade, check and test:

```sh
dotnet tool update --global lispish
lispish upgrade
lispish check
lispish test
```

## What upgrade changes

It rewrites the version in `(:lispish "...")` and leaves the rest of `project.lsp` as you wrote it. A project with
`:packages` is [restored](projects.md#restoring), so that `lispish.lock.json` is current. If restoring fails,
`project.lsp` is put back.

Upgrade then lists other places that name an old version: the `ghcr.io/bittercoder/lispish` images in Dockerfiles,
`.yml` and `.yaml` files in the project's folder. You change those yourself.

```text
project.lsp: (:lispish "0.3") is now (:lispish "0.4").
Change these too:
  Dockerfile:1: ghcr.io/bittercoder/lispish:0.3 to ghcr.io/bittercoder/lispish:0.4
Next: lispish check, then lispish test.
```

Version 0.1 had no `lispish test`. If no file in `tests/` has a `deftest`, upgrade says so. Put each check in a
[test](testing.md) before you run `lispish test`.

`lispish upgrade --to 0.4.2` asks for a version you choose. The Lispish you run it with must be able to run that
version.

In a [library](making-libraries.md)'s folder, upgrade changes what the `.csproj` says of Lispish: the `Lispish`
metadata and the version of `lispish.abstractions`. Projects then need that version to use the next package you pack.
It lists under "Change these too" a version that it can't change, such as one written `$(...)` or one in a
`Directory.Packages.props` file.

## How long a deprecated name lasts

A name is [deprecated](deprecating.md) before it's removed. A name deprecated in 0.2 works in every 0.2 and 0.3 release,
and can be removed in 0.4 or later. While the major version is 0, that means one whole minor series after the one that
deprecated it.

So upgrade one minor version at a time. `lispish check` then shows each deprecated name you use, with its replacement,
while your program still runs.
