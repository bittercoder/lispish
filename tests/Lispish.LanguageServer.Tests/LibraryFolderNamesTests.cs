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
            <AssemblyMetadata Include="Lispish" Value="0.6" />
            <PackageReference Include="lispish.abstractions" Version="0.6.0" />
          </ItemGroup>
        </Project>
        """;

    private const string Uses = "(shout \"a\")\n(shuot \"a\")";

    private static TempWorkspace Library(string csproj = Csproj) => new(("acme.strings.csproj", csproj));

    // What dotnet build leaves of an extension that lists these names.
    private static void Build(TempWorkspace library, string output = "bin/Debug/net10.0", params string[] adds)
    {
        Wrote(library, output, "obj/" + output["bin/".Length..], "acme.strings", adds);
        Assets(library);
    }

    // The assembly, and the list that MSBuild keeps of what a build of the project wrote.
    private static void Wrote(TempWorkspace library, string output, string intermediate, string name, string[] adds,
        string project = "")
    {
        var assembly = Path.Combine(library.Path, project, output, name + ".dll");
        LibraryFixture.Built(assembly, new TestLibrary(name, new Dictionary<string, string>())
        {
            Extensions = [typeof(object)], Adds = adds
        });
        library.Write(Path.Combine(project, intermediate, "acme.strings.csproj.FileListAbsolute.txt"), string.Join('\n',
            assembly, Path.Combine(library.Path, project, intermediate, name + ".dll"),
            Path.Combine(library.Path, project, intermediate, "ref", name + ".dll")));
    }

    private static void Assets(TempWorkspace library, string obj = "obj") => library.Write(obj + "/project.assets.json", new JsonObject
    {
        ["targets"] = new JsonObject { ["net10.0"] = new JsonObject() },
        ["libraries"] = new JsonObject(),
        ["packageFolders"] = new JsonObject(),
        ["projectFileDependencyGroups"] = new JsonObject { ["net10.0"] = new JsonArray() }
    }.ToJsonString());

    private static Server Editor()
    {
        var server = Server.ForCheck(() => new Evaluator());
        server.ReadBuiltLibraries();
        return server;
    }

    private static string[] Said(Server server, TempWorkspace library, string text = Uses, string file = "acme/strings.lsp")
    {
        library.Write(file, text);
        server.BeginMessage();
        return [.. server.Check(Path.Combine(library.Path, file)).Findings.Select(f => f.Message)];
    }

    private static string[] Said(TempWorkspace library, string text = Uses, string file = "acme/strings.lsp") =>
        Said(Editor(), library, text, file);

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
        using var library = Library(Csproj.Replace("<PackageReference Include=\"lispish.abstractions\" Version=\"0.6.0\" />", ""));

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

    [Theory]
    [InlineData("acme.strings.csproj", "<AssemblyName>Other</AssemblyName>")]
    [InlineData("Directory.Build.props", "<AssemblyName>Acme.$(MSBuildProjectName)</AssemblyName>")]
    public void TheNameOfTheAssemblyIsTheOneThatTheBuildWrote(string file, string property)
    {
        using var library = Library();
        if (file.EndsWith(".csproj", StringComparison.Ordinal))
            library.Write(file, Csproj.Replace("</PropertyGroup>", property + "</PropertyGroup>"));
        else library.Write(file, $"<Project><PropertyGroup>{property}</PropertyGroup></Project>");
        Wrote(library, "bin/Debug/net10.0", "obj/Debug/net10.0", "Other", ["shout"]);
        Assets(library);

        Assert.Equal(["'shuot' is not defined"], Said(library));
    }

    [Fact]
    public void ABuildThatCannotBeFoundIsNotAnsweredWithAdviceToBuild()
    {
        using var library = Library();
        library.Write("bin/Debug/net10.0/Elsewhere.dll", "");

        Assert.Equal(["require: there is no module file acme/words.lsp"], Said(library, "(require acme.words)"));
    }

    private static TempWorkspace WithArtifacts()
    {
        var library = new TempWorkspace(("strings/acme.strings.csproj", Csproj));
        Wrote(library, "../artifacts/bin/acme.strings/debug", "../artifacts/obj/acme.strings/debug", "acme.strings",
            ["shout"], "strings");
        Assets(library, "artifacts/obj/acme.strings");
        return library;
    }

    [Fact]
    public void ABuildInAnArtifactsFolderIsRead()
    {
        using var library = WithArtifacts();

        Assert.Equal(["'shuot' is not defined"], Said(library, file: "strings/acme/strings.lsp"));
    }

    [Fact]
    public void ABuildLeftFromBeforeTheArtifactsFolderIsNotRead()
    {
        using var library = WithArtifacts();
        Wrote(library, "bin/Debug/net10.0", "obj/Debug/net10.0", "acme.strings", ["shuot"], "strings");
        Assets(library, "strings/obj");
        File.SetLastWriteTimeUtc(Path.Combine(library.Path, "strings/bin/Debug/net10.0/acme.strings.dll"),
            DateTime.UtcNow.AddMinutes(-5));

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

    [Fact]
    public void AnEditorThatIsNotToldOfFilesSeesABuild()
    {
        using var library = Library();
        var server = Editor();
        Assert.Empty(Said(server, library));

        Build(library, adds: "shuot");
        Assert.Equal(["'shout' is not defined"], Said(server, library));

        Age(library, "bin/Debug/net10.0", 5);
        Build(library, adds: "shout");
        Assert.Equal(["'shuot' is not defined"], Said(server, library));
    }

    [Fact]
    public void AFolderThatBecomesALibraryIsSeenToBe()
    {
        using var library = new TempWorkspace();
        var server = Editor();
        Assert.Equal(2, Said(server, library).Length);

        library.Write("acme.strings.csproj", Csproj);

        Assert.Empty(Said(server, library));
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

    private static readonly TestLibrary Words = new("Acme.Whisper",
        new Dictionary<string, string> { ["acme/whisper.lsp"] = "(module acme.whisper (export bang)) (define (bang) \"!\")" })
    {
        Extensions = [typeof(object)], Adds = ["whisper"]
    };

    private const string UsesBoth =
        "(require acme.whisper :refer (bang))\n(shout (bang))\n(whisper \"a\")\n(shuot \"a\")";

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
    [InlineData("packages/Acme.Whisper/1.0.0/lib/net10.0/Acme.Whisper.dll")]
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
        Changed(client, library.UriOf("bin/Debug/net10.0/acme.strings.dll"));

        Assert.StartsWith("'shuot' is not defined", Assert.Single(Published(client)));
    }

    private static void Changed(TestClient client, string uri) =>
        client.Notify("workspace/didChangeWatchedFiles", new JsonObject
        {
            ["changes"] = new JsonArray(new JsonObject { ["uri"] = uri, ["type"] = 1 })
        });

    private static string[] Published(TestClient client) =>
        [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => (string)d!["message"]!)];

    [Fact]
    public void WhatWasMissingIsLookedForAgain()
    {
        using var library = Library();
        Build(library, adds: "shout");
        Refers(library, Words, "package");
        var package = Path.Combine(library.Path, "packages/Acme.Whisper/1.0.0/lib/net10.0/Acme.Whisper.dll");
        File.Move(package, package + ".away");
        var server = Editor();
        Assert.StartsWith("require: there is no module file", Assert.Single(Said(server, library, UsesBoth)));

        File.Move(package + ".away", package);

        Assert.Equal(["'shuot' is not defined"], Said(server, library, UsesBoth));
    }

    [Fact]
    public void AnAssemblyOfNoLibraryThatIsOpenIsPassedOver()
    {
        using var library = Library();
        library.Write("acme/strings.lsp", Uses);
        using var client = new TestClient();
        client.Initialize(library.RootUri, watching: true);
        client.Open(library.UriOf("acme/strings.lsp"), Uses);
        Published(client);

        Changed(client, new Uri(Path.Combine(Path.GetTempPath(), "other/bin/Debug/net10.0/Other.dll")).AbsoluteUri);
        client.Request("workspace/symbol", new JsonObject { ["query"] = "" });

        Assert.False(client.HasNotification("textDocument/publishDiagnostics"));
    }
}
