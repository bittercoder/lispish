using System.Globalization;
using System.Text.RegularExpressions;

namespace Lispish;

/// <summary>The kinds of <c>lispish new</c> that make a library: its name is the id of its package.</summary>
internal static partial class New
{
    // The test folder and what is built are beside the modules, so a module cannot be in one of them.
    private static readonly string[] Taken = [Testing.Folder, "bin", "obj"];

    private static bool IsLibrary(string kind) => kind is "library" or "extension";

    private static string LibraryName(string kind, string name)
    {
        var lower = name.ToLowerInvariant();
        if (Libraries.IsReserved(lower + "."))
            throw EvalException.CommandLine($"new: {name} is reserved for Lispish", "Reserved library name",
                $"Name it after yourself, as in lispish new {kind} acme.strings.");
        var segments = lower.Split('.');
        return segments.All(s => ProjectName().IsMatch(s)) && !Taken.Contains(segments[0])
                                                           && Parser.Parse(lower) is Symbol
            ? name
            : throw EvalException.CommandLine($"new: {name} cannot be the name of a library", "Not a library name",
                "Start each part with a letter, use letters, digits, - and _ after it and join parts with dots, as in "
                + $"lispish new {kind} acme.strings. It cannot start with {string.Join(", ", Taken)}.");
    }

    private static (string Name, string Text)[] LibraryFiles(string kind, string name)
    {
        var csharp = kind == "extension";
        var module = name.ToLowerInvariant();
        var file = ModuleNames.ToFile(module);
        var last = module[(module.LastIndexOf('.') + 1)..];
        (string, string)[] files =
        [
            ($"{name}.csproj", Csproj(module, csharp)),
            (file, csharp ? ShoutingModule(module) : PlainModule(module)),
            ($"tests/{last}.lsp", csharp ? ShoutingTest(module) : PlainTest(module)),
            (".gitignore", """
                bin/
                obj/

                """),
            ("README.md", LibraryReadme(name, module, file)),
            ("AGENTS.md", Agents("lispish"))
        ];
        return csharp ? [.. files, ("Shouting.cs", Shouting(name, module))] : files;
    }

    private static string Csproj(string module, bool csharp)
    {
        // Modules under one folder, or the one module of a name without dots and those under it.
        var top = module.Split('.')[0];
        var embedded = module.Contains('.')
            ? Embed($"{top}\\**\\*.lsp", $"{top}/%(RecursiveDir)%(Filename).lsp")
            : Embed($"{top}.lsp", $"{top}.lsp") + "\n" + Embed($"{top}\\**\\*.lsp", $"{top}/%(RecursiveDir)%(Filename).lsp");
        var references = csharp
            ? $"""

                  <ItemGroup>
                    <PackageReference Include="lispish.abstractions" Version="{VersionRequirement.AsPackage(VersionRequirement.ForNewProject(LispishVersion.Current))}" />
                  </ItemGroup>

              """
            : "";
        return $"""
            <Project Sdk="Microsoft.NET.Sdk">

              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Version>0.1.0</Version>
              </PropertyGroup>

              <ItemGroup>
            {embedded}
                <AssemblyMetadata Include="Lispish" Value="{VersionRequirement.ForNewProject(LispishVersion.Current)}" />
              </ItemGroup>
            {references}
            </Project>

            """;

        static string Embed(string include, string named) =>
            $"""
                <EmbeddedResource Include="{include}" WithCulture="false"
                                  LogicalName="{PackageLibrary.ResourceFolder}{named}" />
            """;
    }

    private static string PlainModule(string module) => $"""
        (module {module} (export greeting))

        (defn greeting
          "Returns a greeting for who."
          [who]
          (str "Hello, " who "!"))

        """;

    private static string ShoutingModule(string module) => $"""
        (module {module} (export greeting))

        ; shout is written in C#, in Shouting.cs.
        (defn greeting
          "Returns a greeting for who, in capitals."
          [who]
          (str "Hello, " (shout who) "!"))

        """;

    private static string PlainTest(string module) => $"""
        (require lispish.testing :refer (deftest is))
        (require {module} :refer (greeting))

        (deftest "greets by name"
          (is (= "Hello, Ada!" (greeting "Ada"))))

        """;

    private static string ShoutingTest(string module) => $"""
        (require lispish.testing :refer (deftest is))
        (require {module} :refer (greeting))

        (deftest "greets by name"
          (is (= "Hello, ADA!" (greeting "Ada"))))

        (deftest "shouts"
          (is (= "ADA" (shout "Ada"))))

        """;

    private static string Shouting(string name, string module)
    {
        // As C# names a namespace, which also keeps it from being a keyword.
        var space = string.Join('.', name.Split('.').Select(part => string.Concat(
            part.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries)
                .Select(word => char.ToUpper(word[0], CultureInfo.InvariantCulture) + word[1..]))));
        return $$"""
            using Lispish;

            // The names after the class are what it adds, for editors, which don't run it.
            [assembly: LispishExtension(typeof({{space}}.Shouting), "shout")]

            namespace {{space}};

            public sealed class Shouting : ILispishExtension
            {
                public string Name => "{{module}}";

                public void Register(LispishRegistrar lispish) => lispish.Function("shout",
                    args => args[0] is StringValue text
                        ? new StringValue(text.Value.ToUpperInvariant())
                        : throw EvalException.BadArgument("shout", 0, "a String", args[0],
                            "Give a string, as in (shout \"a\")."),
                    "text", "Returns the text in capitals.");
            }

            """;
    }

    private static string LibraryReadme(string name, string module, string file) => $"""
        # {name}

        A Lispish library. Its module `{module}` is in `{file}`, and modules under it go in the folder beside that.

        ```sh
        lispish test     # runs the tests in tests/
        lispish check    # reports mistakes without running anything
        lispish pack     # tests it and makes bin/pack/{name}.<version>.nupkg
        ```

        To try the package from an app, add `bin/pack` as a package source in the app's `nuget.config`, then list the
        package in its `project.lsp`:

        ```lisp
        (:packages ("{name}" "<version>"))
        ```

        `<version>` is the `<Version>` in `{name}.csproj`. Change that before you pack a change that others will use.

        """;
}
