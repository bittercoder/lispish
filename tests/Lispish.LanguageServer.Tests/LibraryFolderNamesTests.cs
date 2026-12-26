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

    private static void Assets(TempWorkspace library) => library.Write("obj/project.assets.json", new JsonObject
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
}
