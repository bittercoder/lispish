using System.Text.Json;
using System.Text.Json.Nodes;
using Lispish.Tests;

namespace Lispish.LanguageServer.Tests;

/// <summary>The names that a library's C# adds, in the library's own folder.</summary>
public class LibraryFolderNamesTests
{
    private const string Csproj = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
          <ItemGroup>
            <AssemblyMetadata Include="Lispish" Value="0.5" />
            <PackageReference Include="lispish.abstractions" Version="0.5.0" />
          </ItemGroup>
        </Project>
        """;

    private const string Uses = "(shout \"a\")\n(shuot \"a\")";

    private static TempWorkspace Library(string csproj = Csproj) => new(("acme.strings.csproj", csproj));

    // What dotnet build leaves of an extension that lists these names.
    private static void Build(TempWorkspace library, string output = "bin/Debug/net10.0", params string[] adds)
    {
        LibraryFixture.Built(Path.Combine(library.Path, output, "acme.strings.dll"),
            new TestLibrary("acme.strings", new Dictionary<string, string>())
            {
                Extensions = [typeof(object)], Adds = adds
            });
        Assets(library);
    }

    private static void Assets(TempWorkspace library, string obj = "obj") => library.Write(obj + "/project.assets.json", new JsonObject
    {
        ["targets"] = new JsonObject { ["net10.0"] = new JsonObject() },
        ["libraries"] = new JsonObject(),
        ["packageFolders"] = new JsonObject(),
        ["projectFileDependencyGroups"] = new JsonObject { ["net10.0"] = new JsonArray() }
    }.ToJsonString());

    private static string[] Said(TempWorkspace library, string text = Uses, string file = "acme/strings.lsp")
    {
        library.Write(file, text);
        var server = Server.ForCheck(() => new Evaluator());
        return [.. server.Check(Path.Combine(library.Path, file)).Findings.Select(f => f.Message)];
    }

    [Theory]
    [InlineData("acme/strings.lsp")]
    [InlineData("tests/strings.lsp")]
    public void ANameThatTheBuildListsIsDefined(string file)
    {
        using var library = Library();
        Build(library, adds: "shout");

        Assert.Equal(["'shuot' is not defined"], Said(library, file: file));
    }

    [Fact]
    public void ANameThatTheBuildListsCompletes()
    {
        using var library = Library();
        Build(library, adds: "shout");
        library.Write("acme/strings.lsp", "(sho");
        using var client = new TestClient();
        client.Initialize(library.RootUri);
        client.Open(library.UriOf("acme/strings.lsp"), "(sho");

        var items = client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(library.UriOf("acme/strings.lsp")),
            ["position"] = TestClient.Position(0, 4)
        })["result"]!["items"]!.AsArray();

        Assert.Contains("shout", items.Select(i => (string)i!["label"]!));
    }

    [Fact]
    public void BeforeItIsBuiltNoNameIsUnknown()
    {
        using var library = Library();

        Assert.Empty(Said(library));
    }

    [Fact]
    public void BeforeItIsBuiltAModuleThatIsNotFoundSaysToBuild()
    {
        using var library = Library();

        Assert.Equal(["require: there is no module file acme/words.lsp; dotnet build gets the modules of what the library refers to"],
            Said(library, "(require acme.words)"));
    }

    [Fact]
    public void WithNoNamesListedNoNameIsUnknown()
    {
        using var library = Library();
        Build(library);

        Assert.Empty(Said(library));
    }

    [Fact]
    public void AnAssemblyThatCannotBeReadLeavesNoNameUnknown()
    {
        using var library = Library();
        library.Write("bin/Debug/net10.0/acme.strings.dll", "not an assembly");

        Assert.Empty(Said(library));
    }

    [Fact]
    public void ALibraryThatRefersToNothingHasEveryUnknownNameReported()
    {
        using var library = Library(Csproj.Replace("<PackageReference Include=\"lispish.abstractions\" Version=\"0.5.0\" />", ""));

        Assert.Equal(["'shout' is not defined", "'shuot' is not defined"], Said(library));
    }

    private static void Age(TempWorkspace library, string output, int minutes) => File.SetLastWriteTimeUtc(
        Path.Combine(library.Path, output, "acme.strings.dll"), DateTime.UtcNow.AddMinutes(-minutes));

    [Theory]
    [InlineData("bin/Debug/net10.0", "bin/Release/net10.0")]
    [InlineData("bin/Release/net10.0", "bin/Debug/net10.0")]
    public void TheLatestBuildIsTheOneRead(string before, string after)
    {
        using var library = Library();
        Build(library, before, "shuot");
        Age(library, before, 5);
        Build(library, after, "shout");

        Assert.Equal(["'shuot' is not defined"], Said(library));
    }

    [Fact]
    public void OfSeveralFrameworksTheOneThatWouldBeLoadedIsRead()
    {
        using var library = Library(Csproj.Replace("<TargetFramework>net10.0</TargetFramework>",
            "<TargetFrameworks>net10.0;netstandard2.0</TargetFrameworks>"));
        Build(library, "bin/Debug/net10.0", "shout");
        Age(library, "bin/Debug/net10.0", 1);
        Build(library, "bin/Debug/netstandard2.0", "shuot");

        Assert.Equal(["'shuot' is not defined"], Said(library));
    }

    [Fact]
    public void AFrameworkThatIsNoLongerTargetedIsNotRead()
    {
        using var library = Library(Csproj.Replace("net10.0", "netstandard2.0"));
        Build(library, "bin/Debug/net10.0", "shuot");
        Age(library, "bin/Debug/net10.0", 5);
        Build(library, "bin/Debug/netstandard2.0", "shout");

        Assert.Equal(["'shuot' is not defined"], Said(library));
    }

    [Fact]
    public void TheAssemblyMayHaveANameOfItsOwn()
    {
        using var library = Library(Csproj.Replace("</PropertyGroup>", "<AssemblyName>Other</AssemblyName></PropertyGroup>"));
        Build(library, adds: "shout");
        var bin = Path.Combine(library.Path, "bin/Debug/net10.0");
        File.Move(Path.Combine(bin, "acme.strings.dll"), Path.Combine(bin, "Other.dll"));

        Assert.Equal(["'shuot' is not defined"], Said(library));
    }

    [Fact]
    public void ABuildInAnArtifactsFolderIsRead()
    {
        using var library = new TempWorkspace(("strings/acme.strings.csproj", Csproj));
        LibraryFixture.Built(Path.Combine(library.Path, "artifacts/bin/acme.strings/debug/acme.strings.dll"),
            new TestLibrary("acme.strings", new Dictionary<string, string>())
            {
                Extensions = [typeof(object)], Adds = ["shout"]
            });
        Assets(library, "artifacts/obj/acme.strings");

        Assert.Equal(["'shuot' is not defined"], Said(library, file: "strings/acme/strings.lsp"));
    }

    [Fact]
    public void ARebuildIsReadAgain()
    {
        using var library = Library();
        Build(library, adds: "shuot");
        Age(library, "bin/Debug/net10.0", 5);
        Assert.Equal(["'shout' is not defined"], Said(library));

        Build(library, adds: "shout");

        Assert.Equal(["'shuot' is not defined"], Said(library));
    }

    // A package that the library refers to, in a packages folder as NuGet leaves it, or a project that it refers to,
    // whose assembly the build copies beside the library's own.
    private static void Refers(TempWorkspace library, TestLibrary other, string type)
    {
        var id = $"{other.Id}/{other.Version}";
        var runtime = type == "package" ? $"lib/net10.0/{other.Id}.dll" : $"bin/placeholder/{other.Id}.dll";
        LibraryFixture.Built(Path.Combine(library.Path,
            type == "package" ? $"packages/{id}/{runtime}" : $"bin/Debug/net10.0/{other.Id}.dll"), other);
        library.Write("obj/project.assets.json", new JsonObject
        {
            ["targets"] = new JsonObject
            {
                ["net10.0"] = new JsonObject
                {
                    [id] = new JsonObject { ["type"] = type, ["runtime"] = new JsonObject { [runtime] = new JsonObject() } }
                }
            },
            ["libraries"] = new JsonObject { [id] = new JsonObject { ["type"] = type, ["path"] = id } },
            ["packageFolders"] = new JsonObject
            {
                [Path.Combine(library.Path, "packages") + Path.DirectorySeparatorChar] = new JsonObject()
            },
            ["projectFileDependencyGroups"] = new JsonObject { ["net10.0"] = new JsonArray($"{other.Id} >= {other.Version}") }
        }.ToJsonString());
    }

    private static readonly TestLibrary Words = new("Acme.Words",
        new Dictionary<string, string> { ["acme/words.lsp"] = "(module acme.words (export bang)) (define (bang) \"!\")" })
    {
        Extensions = [typeof(object)], Adds = ["whisper"]
    };

    private const string UsesBoth =
        "(require acme.words :refer (bang))\n(shout (bang))\n(whisper \"a\")\n(shuot \"a\")";

    [Theory]
    [InlineData("package")]
    [InlineData("project")]
    public void WhatTheLibraryRefersToGivesItsNamesAndModules(string type)
    {
        using var library = Library();
        Build(library, adds: "shout");
        Refers(library, Words, type);

        Assert.Equal(["'shuot' is not defined"], Said(library, UsesBoth));
    }

    [Theory]
    [InlineData("obj/project.assets.json")]
    [InlineData("packages/Acme.Words/1.0.0/lib/net10.0/Acme.Words.dll")]
    public void WithSomeOfWhatItRefersToMissingNoNameIsUnknown(string gone)
    {
        using var library = Library();
        Build(library, adds: "shout");
        Refers(library, Words, "package");
        library.Delete(gone);

        Assert.Empty(Said(library));
    }

    [Fact]
    public void ABuildWhileTheEditorIsOpenUpdatesWhatItSays()
    {
        using var library = Library();
        library.Write("acme/strings.lsp", Uses);
        using var client = new TestClient();
        client.Initialize(library.RootUri, watching: true);
        Assert.Contains("**/bin/**/*.dll",
            client.ServerRequest("client/registerCapability")["params"]!.ToJsonString());
        client.Open(library.UriOf("acme/strings.lsp"), Uses);
        Assert.Empty(Published(client));

        Build(library, adds: "shout");
        client.Notify("workspace/didChangeWatchedFiles", new JsonObject
        {
            ["changes"] = new JsonArray(new JsonObject
            {
                ["uri"] = library.UriOf("bin/Debug/net10.0/acme.strings.dll"), ["type"] = 1
            })
        });

        Assert.StartsWith("'shuot' is not defined", Assert.Single(Published(client)));
    }

    private static string[] Published(TestClient client) =>
        [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => (string)d!["message"]!)];
}
