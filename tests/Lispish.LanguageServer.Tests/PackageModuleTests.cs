using System.Text.Json.Nodes;
using Lispish.Tests;

namespace Lispish.LanguageServer.Tests;

/// <summary>The modules of the packages of a project that lispish restore has been run in.</summary>
public class PackageModuleTests
{
    private const string Strings = """
        (module acme.strings (export shout with-shout))
        (require acme.words :refer (bang))
        (defn shout
          "Says it loudly."
          [text]
          (str text (bang)))
        (defmacro with-shout [name text & body]
          (declare (shape (:name name) text & body))
          `(let [~name (shout ~text)] ~@body))
        """;

    private static readonly TestLibrary Words = new("Acme.Words",
        new Dictionary<string, string> { ["acme/words.lsp"] = "(module acme.words (export bang)) (defn bang [] \"!\")" });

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
        Assert.Contains("(defn shout [text]", hover);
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
    public void AFileElsewhereThatDeclaresTheModuleDoesNotTakeItFromThePackage()
    {
        using var workspace = Project("(require acme.strings :as s)\n(s/shout \"a\")\n");
        workspace.Write("other/mine.lsp", "(module acme.strings (export shout))\n(defn shout [s] s)\n");
        using var client = Start(workspace);
        var found = client.Request("textDocument/definition", At(workspace, 1, 4))["result"]!;
        Assert.EndsWith("strings.lsp", (string)found["uri"]!);
    }

    [Fact]
    public void PackagesThatCannotBeListedTogetherGiveNothing()
    {
        // Acme's modules can be under another package's name, which is the one way for two to have a module.
        var other = Words with { Id = "Acme" };
        using var workspace = Project("(require acme.words)\n", true, Words, other);
        LibraryFixture.Restored(workspace.Path, [(Words.Id, "1.0.0"), (other.Id, "1.0.0")], Words, other);
        workspace.Write("project.lsp", $"(project app (:lispish \"{LispishVersion.Current}\") "
            + $"(:packages (\"{Words.Id}\" \"1.0.0\") (\"{other.Id}\" \"1.0.0\")) (:main \"app.lsp\"))");
        using var client = Start(workspace);
        Assert.Contains("require: there is no module file acme/words.lsp", Messages(client));
    }

    // Goes to the definition of s/shout and opens the copy that the editor is told of.
    private static (string Uri, string Text) OpenCopy(TestClient client, TempWorkspace workspace)
    {
        var found = client.Request("textDocument/definition", At(workspace, 1, 4))["result"]!;
        var uri = (string)found["uri"]!;
        var text = File.ReadAllText(new Uri(uri).LocalPath);
        client.Open(uri, text);
        return (uri, text);
    }

    private static JsonObject In(string uri, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(uri),
        ["position"] = TestClient.Position(line, character)
    };

    [Fact]
    public void AnOpenedCopyIsStillTheFileOfThePackage()
    {
        using var workspace = Project(User);
        using var client = Start(workspace);
        Assert.Empty(Messages(client));
        var (uri, _) = OpenCopy(client, workspace);
        Assert.Empty(Messages(client));

        // What it requires is what the package sees, and (bang) is in the package that it depends on.
        var found = client.Request("textDocument/definition", In(uri, 5, 13))["result"]!;
        Assert.EndsWith(Path.Combine("Acme.Words", "1.0.0", "acme", "words.lsp"),
            new Uri((string)found["uri"]!).LocalPath);

        var rename = In(uri, 2, 10);
        rename["newName"] = "yell";
        Assert.Contains("comes from the package Acme.Strings",
            (string)client.Request("textDocument/rename", rename)["error"]!["message"]!);

        var symbols = client.Request("workspace/symbol", new JsonObject { ["query"] = "shout" })["result"]!.AsArray();
        Assert.Empty(symbols);
    }

    [Fact]
    public void TwoProjectsEachSeeTheirOwnVersionOfAPackage()
    {
        TestLibrary Versioned(string version, string word) => new("Acme.Versioned",
            new Dictionary<string, string>
            {
                ["acme/versioned.lsp"] = $"(module acme.versioned (export say))\n(defn say [] \"{word}\")\n"
            }) { Version = version };

        const string app = "(require acme.versioned :as s)\n(s/say)\n";
        using var first = Project(app, true, Versioned("1.0.0", "one"));
        using var second = Project(app, true, Versioned("2.0.0", "two"));
        using var client = new TestClient();
        Packages.TestCache.Value = Path.Combine(first.Path, ".cache");
        client.Initialize(first.RootUri, [first.RootUri, second.RootUri]);
        foreach (var (workspace, word) in new[] { (first, "one"), (second, "two"), (first, "one") })
        {
            client.Open(workspace.UriOf("app.lsp"), app);
            var found = client.Request("textDocument/definition", At(workspace, 1, 4))["result"]!;
            Assert.Contains(word, File.ReadAllText(new Uri((string)found["uri"]!).LocalPath));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NamesThatAnExtensionListsAreKnownAndOthersAreStillJudged(bool lists)
    {
        var extended = Words with
        {
            Id = "Acme.Lists" + lists, Files = new Dictionary<string, string>(), Extensions = [typeof(PackageModuleTests)], Adds = lists ? ["made-by-it"] : []
        };
        using var workspace = Project("(made-by-it 1)\n(nothing-makes-this 2)\n", true, extended);
        using var client = Start(workspace);
        Assert.Equal(lists ? ["'nothing-makes-this' is not defined"] : Array.Empty<string>(), Messages(client));
    }

    [Fact]
    public void RestoringIsSeenWithoutRestartingTheServer()
    {
        using var workspace = Project(User, restored: false);
        using var client = Start(workspace);
        Assert.NotEmpty(Messages(client));
        LibraryFixture.Restored(workspace.Path, [(Package.Id, Package.Version)], Package, Words);
        client.Open(workspace.UriOf("app.lsp"), User);
        Assert.Empty(Messages(client));
    }

    [Theory]
    [InlineData("(package \"Acme.Words\" \"1.0.0\")\n", 0)]
    [InlineData("", 1)]
    public void AModuleThatAPackageFormOfAnotherFileMayGiveIsNotSaidToBeMissing(string form, int warnings)
    {
        using var workspace = new TempWorkspace(
            ("app.lsp", form + "(require \"b.lsp\")\n"), ("b.lsp", "(require acme.words)\n"));
        using var client = new TestClient();
        client.Initialize(workspace.RootUri);
        client.Open(workspace.UriOf("b.lsp"), "(require acme.words)\n");
        Assert.Equal(warnings, Messages(client).Length);
    }
}
