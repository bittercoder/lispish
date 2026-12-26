# Libraries in packages

A *library* is a NuGet package that holds `.lsp` files. A [project](projects.md) lists the package and requires its
modules. Releases after 0.4.0 can use libraries.

```lisp no-run
(project greeter
  (:lispish "0.4")
  (:packages ("Acme.Strings" "1.0.0"))
  (:main "app.lsp"))
```

```lisp no-run
; app.lsp
(require acme.strings :as s)
(println (s/shout "hello"))
```

[`lispish restore`](projects.md#restoring) gets the package as it gets any other. `lispish`, `lispish-web`,
`lispish check`, `lispish test` and `lispish publish` then see its modules. A restored or published folder runs with no
.NET SDK and no network.

## Making a library

A library is a .NET class library with no C# in it. Keep each module in the folder that its name spells: `acme.strings`
is `acme/strings.lsp`. Its modules are [named after the package](#naming-modules).

```lisp no-run
; acme/strings.lsp
(module acme.strings (export shout))

(define (shout text)
  "Returns the text with an exclamation mark."
  (str text "!"))
```

Put `Acme.Strings.csproj` in the folder above `acme`. It embeds the files in the assembly, under names that start
`lispish/`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Version>1.0.0</Version>
  </PropertyGroup>
  <ItemGroup>
    <EmbeddedResource Include="acme\**\*.lsp" WithCulture="false"
                      LogicalName="lispish/acme/%(RecursiveDir)%(Filename).lsp" />
  </ItemGroup>
</Project>
```

```sh
dotnet pack -o out
```

Publish the `.nupkg` in `out` as you would any package, to nuget.org or to a source that your `nuget.config` names. The
package targets .NET 10, so it works with Lispish on .NET 10 and 11.

To test the library, require its modules from a test file in a `tests` folder beside `acme`. A require by name looks in
the folders above the file, so it finds your sources:

```sh
lispish test tests/strings.lsp
```

A library that needs a newer Lispish can say which. A project on an older one then gets an error that names both
versions:

```xml
<ItemGroup>
  <AssemblyMetadata Include="Lispish" Value="0.4" />
</ItemGroup>
```

## Naming modules

A package's modules are named after its id, in lower case. `Acme.Strings` can hold `acme.strings`, in
`acme/strings.lsp`, and modules under it such as `acme.strings.words`, in `acme/strings/words.lsp`. Names that start
`lispish.` are reserved.

Loading a package that has any other module is an error that says what to rename, and so is restoring it. To find out
before you pack, run `lispish check` in the folder of the `.csproj`. It warns about each file that the package would
hold under another name, if the `.csproj` embeds the files as the one above does.

`lispish check` doesn't run MSBuild. It says nothing about a project that has an import, an `Exclude` or a `Remove` on
embedded files, or a condition on them or on the id. The same goes for a `Directory.Build` file that sets the id or
embeds files. It also passes over a `LogicalName` that takes a property or a list from MSBuild.

## What a module sees

A module of a package is apart from the program. It sees the language, its own package and the packages that its package
depends on. It can't see names that the program defines, or files on disk.

- Name other packages as `PackageReference` items in the `.csproj`. The `(package ...)` form is an error in a library.
- `(require "helper.lsp")` reads a file from the same folder of the package.
- A `require` that a macro of the library writes means what it means in the library. A module or path that the caller
  passes to the macro, or that the macro builds with code, is found from the file that calls it.
- `load` is an error in a library, because what it defines would be global.

The project can require only the packages that it lists. To require a module of a dependency, list that package too.

A file of the program comes before a package module of the same name. Two listed packages can't have a module of one
name. That can only happen when one id starts with the other, as with `Acme` and `Acme.Strings`.

## Adding C#

A library can also carry an [extension](extensions.md), for functions and forms written in C#. Reference
`lispish.abstractions`, at a version after 0.4.0, and name the class in an assembly attribute:

```csharp
using Lispish;

[assembly: LispishExtension(typeof(Acme.Shouting), "upper")]

namespace Acme;

public sealed class Shouting : ILispishExtension
{
    public string Name => "acme.shouting";

    public void Register(LispishRegistrar lispish) => lispish.Function("upper",
        args => args[0] is StringValue text
            ? new StringValue(text.Value.ToUpperInvariant())
            : throw EvalException.BadArgument("upper", 0, "a String", args[0], "Give a string, as in (upper \"a\")."),
        "text", "Returns the text in capitals.");
}
```

A project gets the extensions of the packages that it references: those it lists, and those that they depend on. A
library that wraps another's functions works without its users listing that one. A package outside the project's
dependencies adds nothing.

An extension's functions are available to the whole program, without a `require`. The class needs a public constructor
with no parameters.

List the names that the extension adds after the class, for editors, which don't run it. Neither those names nor the
extension's own `Name` can start `lispish.`.

## Errors and editors

An error inside a library shows the library's source, with the package and version in the file name:

```text
  ┌─ package:Acme.Strings/1.0.0/acme/strings.lsp:5:3
```

Editors read a project's modules from what `lispish restore` wrote, so run it after you change `:packages`. Completion,
hover and signature help then include them. Go to definition opens a copy of the file, and names from a package can't be
renamed.

Editors don't run a package's C# code. They take the names that the attribute lists as defined. If an extension lists
none, they don't warn about undefined names in that project. `lispish check` runs the extension and does warn.

In a script or the REPL, `(package "Acme.Strings" "1.0.0")` loads a library, and you can require its modules afterwards.
The REPL doesn't read `project.lsp`.
