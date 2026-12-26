using System.Text.Json.Nodes;
using Lispish.Tests;

namespace Lispish.LanguageServer.Tests;

/// <summary>The modules of the packages of a project that lispish restore has been run in.</summary>
public class PackageModuleTests
{
    private const string Strings = """
        (module acme.strings (export shout with-shout))
        (require acme.words :refer (bang))
        (define (shout text)
          "Says it loudly."
          (str text (bang)))
        (defmacro with-shout (name text & body)
          (declare (shape (:name name) text & body))
          `(let (,name (shout ,text)) ,@body))
        """;

    private static readonly TestLibrary Words = new("Acme.Words",
        new Dictionary<string, string> { ["acme/words.lsp"] = "(module acme.words (export bang)) (define (bang) \"!\")" });

    private static readonly TestLibrary Package = new("Acme.Strings",
        new Dictionary<string, string> { ["acme/strings.lsp"] = Strings }) { Needs = ["Acme.Words"] };

    private const string User = """
        (require acme.strings :as s :refer (with-shout))
        (s/shout "a")
        (with-shout x "b" x)
        """;

    private static TempWorkspace Project(string user, bool restored = true, params TestLibrary[] libraries)
    {
        if (libraries.Length == 0) libraries = [Package, Words];
        var listed = libraries[0];
        var workspace = new TempWorkspace(
            ("project.lsp", $"(project app (:lispish \"{LispishVersion.Current}\") "
                + $"(:packages (\"{listed.Id}\" \"{listed.Version}\")) (:main \"app.lsp\"))"),
            ("app.lsp", user));
        if (restored) LibraryFixture.Restored(workspace.Path, [(listed.Id, listed.Version)], libraries);
        return workspace;
    }

    private static TestClient Start(TempWorkspace workspace)
    {
        // Where the server writes a package's files, which is not to be the user's cache. Its thread inherits this.
        Packages.TestCache.Value = Path.Combine(workspace.Path, ".cache");
        var client = new TestClient();
        client.Initialize(workspace.RootUri);
        client.Open(workspace.UriOf("app.lsp"), File.ReadAllText(Path.Combine(workspace.Path, "app.lsp")));
        return client;
    }

    private static JsonObject At(TempWorkspace workspace, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(workspace.UriOf("app.lsp")),
        ["position"] = TestClient.Position(line, character)
    };

    private static string[] Messages(TestClient client) =>
        [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => (string)d!["message"]!)];

    [Fact]
    public void ARestoredProjectHasNoWarnings()
    {
        using var workspace = Project(User);
        using var client = Start(workspace);
        Assert.Empty(Messages(client));
    }

    [Fact]
    public void DefinitionGoesToACopyOfTheFileInThePackage()
    {
        using var workspace = Project(User);
        using var client = Start(workspace);
        var found = client.Request("textDocument/definition", At(workspace, 1, 4))["result"]!;
        var file = new Uri((string)found["uri"]!).LocalPath;
        Assert.EndsWith(Path.Combine("Acme.Strings", "1.0.0", "acme", "strings.lsp"), file);
        Assert.Equal(Strings, File.ReadAllText(file));
        Assert.Equal(2, (int)found["range"]!["start"]!["line"]!);
    }

    [Fact]
    public void HoverCompletionAndSignatureHelpReadThePackage()
    {
        using var workspace = Project(User);
        using var client = Start(workspace);
        var hover = client.Request("textDocument/hover", At(workspace, 1, 4))["result"]!.ToJsonString();
        Assert.Contains("shout text", hover);
        Assert.Contains("acme.strings", hover);
        var completions = client.Request("textDocument/completion", At(workspace, 1, 3))["result"]!.ToJsonString();
        Assert.Contains("s/shout", completions);
        var signature = client.Request("textDocument/signatureHelp", At(workspace, 1, 9))["result"]!.ToJsonString();
        Assert.Contains("shout text", signature);
    }

    [Fact]
    public void ANameOfAPackageCannotBeRenamed()
    {
        using var workspace = Project(User);
        using var client = Start(workspace);
        var parameters = At(workspace, 1, 4);
        parameters["newName"] = "yell";
        var response = client.Request("textDocument/rename", parameters);
        Assert.Contains("comes from the package Acme.Strings", (string)response["error"]!["message"]!);
    }

    [Fact]
    public void AnUnrestoredProjectSaysToRestore()
    {
        using var workspace = Project(User, restored: false);
        using var client = Start(workspace);
        Assert.Contains("require: there is no module file acme/strings.lsp; lispish restore gets the modules of the project's packages",
            Messages(client));
    }

    [Fact]
    public void AModuleOfAPackageThatIsNotListedIsMissing()
    {
        using var workspace = Project("(require acme.words)\n");
        using var client = Start(workspace);
        Assert.Contains("require: there is no module file acme/words.lsp", Messages(client));
    }

    [Fact]
    public void NamesAreNotJudgedWhereAPackageHasAnExtensionThatIsNotRun()
    {
        var extended = Words with { Id = "Acme.Extended", Extensions = [typeof(PackageModuleTests)] };
        using var workspace = Project("(made-by-the-extension 1)\n", true, extended);
        using var client = Start(workspace);
        Assert.Empty(Messages(client));
    }
}
