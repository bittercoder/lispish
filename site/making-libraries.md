# Making a library

A [library](libraries.md) is a NuGet package that holds Lispish modules. `lispish new` makes one that you can test and
pack straight away. This needs the .NET SDK. Releases from 0.5.0 have these commands.

```sh
lispish new library acme.strings
cd acme.strings
lispish test
lispish pack
```

`lispish pack` writes `bin/pack/acme.strings.0.1.0.nupkg`. The folder holds these files:

| File | Holds |
|---|---|
| `acme.strings.csproj` | the package's id and version, and which files go in it |
| `acme/strings.lsp` | the module `acme.strings`, with one function, `greeting` |
| `tests/strings.lsp` | a test of it |

## Using it from an app

Make an app beside the library:

```sh
cd ..
lispish new console hello
cd hello
```

Tell NuGet where the package is, in a `nuget.config` file in the app's folder:

```xml
<configuration>
  <packageSources>
    <add key="local" value="../acme.strings/bin/pack" />
  </packageSources>
</configuration>
```

Add `(:packages ("acme.strings" "0.1.0"))` to `project.lsp`. Then replace `src/app.lsp` with this:

```lisp no-run
(require acme.strings :as s)
(System.Console:WriteLine (s/greeting "Ada"))
```

```sh
lispish restore
lispish
```

To share the library, push the `.nupkg` to nuget.org or another source, as you would any package. NuGet keeps each
version that it has downloaded. Change `<Version>` in the `.csproj` before you pack a change.

## Testing and packing

A folder is a library if it has no `project.lsp` and its `.csproj` has the `Lispish` metadata shown under
[Naming modules](#naming-modules). Keep one library in each folder.

`lispish test` builds the package and runs the files in `tests/`. A require by name finds the files in your folder, so
errors point at your sources. `lispish check` reports mistakes without running anything. It builds the package first if
the library refers to another project or package, to learn the names that they add.

`lispish pack` writes the package only if all of these hold:

- Lispish can load it, as it would for an app.
- `check` finds no errors.
- Each module in the folder that is named after the package is also in the package.
- The tests pass. Here they can require only what is in the package.

## Naming modules

A package's modules are named after its id, in lower case. `Acme.Strings` can hold `acme.strings`, in
`acme/strings.lsp`, and modules under it such as `acme.strings.words`, in `acme/strings/words.lsp`. Names that start
`lispish.` are reserved.

Loading a package that has any other module is an error that says what to rename, and so is restoring or packing it.
`lispish check` warns about such a file, if the `.csproj` embeds files as the one below does:

```xml
<ItemGroup>
  <EmbeddedResource Include="acme\**\*.lsp" WithCulture="false"
                    LogicalName="lispish/acme/%(RecursiveDir)%(Filename).lsp" />
  <AssemblyMetadata Include="Lispish" Value="{{series}}" />
</ItemGroup>
```

The last line says which Lispish the library needs. A project on an older one gets an error that names both versions.

The warning doesn't run MSBuild. It says nothing about a project that has an import, an `Exclude` or a `Remove` on
embedded files, or a condition on them or on the id. The same goes for a `Directory.Build` file that sets the id or
embeds files, and for a `LogicalName` that takes a property or a list from MSBuild.

## Adding C#

`lispish new extension acme.strings` makes a library that also has an [extension](extensions.md), for functions and
forms written in C#. `Shouting.cs` adds a function, `shout`, and names its class in an assembly attribute:

```csharp
[assembly: LispishExtension(typeof(Acme.Strings.Shouting), "shout")]
```

The names after the class are the ones it adds, for editors. Neither the names nor the extension's own `Name` can
start `lispish.`.

In the library's own folder, your editor reads the names from the last build. It doesn't build or run your code. Run
`dotnet build` or `lispish test` after you change the list.

Until the library is built, the editor doesn't warn about undefined names there. The same is true if an extension lists
no names.

A project gets the extensions of the packages that it references: those it lists, and those that they depend on. Their
functions are available to the whole program, without a `require`. The class needs a public constructor with no
parameters.
