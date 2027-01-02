using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>Shared helpers for the tests of how names are followed between files.</summary>
internal static class Ws
{
    public static TestClient Start(TempWorkspace ws, params string[] open)
    {
        var client = new TestClient();
        client.Initialize(ws.RootUri);
        foreach (var file in open) client.Open(ws.UriOf(file), File.ReadAllText(Path.Combine(ws.Path, file)));
        return client;
    }

    public static JsonObject At(TempWorkspace ws, string file, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(ws.UriOf(file)),
        ["position"] = TestClient.Position(line, character)
    };

    public static string Where(JsonNode location) =>
        $"{Path.GetFileName((string)location["uri"]!)}:{(int)location["range"]!["start"]!["line"]!}:{(int)location["range"]!["start"]!["character"]!}";

    public static string[] Refs(TestClient client, TempWorkspace ws, string file, int line, int character)
    {
        var p = At(ws, file, line, character);
        p["context"] = new JsonObject { ["includeDeclaration"] = true };
        return client.Request("textDocument/references", p)["result"]!.AsArray().Select(l => Where(l!)).Order().ToArray();
    }

    /// <summary>Renames and applies the edits, giving the new text of each file that changed, by file name.</summary>
    public static Dictionary<string, string> Rename(TestClient client, TempWorkspace ws, string file, int line, int character, string name)
    {
        var p = At(ws, file, line, character);
        p["newName"] = name;
        var response = client.Request("textDocument/rename", p);
        var result = new Dictionary<string, string>();
        foreach (var (uri, edits) in response["result"]!["changes"]!.AsObject())
        {
            var name2 = Path.GetFileName(new Uri(uri).LocalPath);
            var text = File.ReadAllText(Path.Combine(ws.Path, name2));
            var index = new TextIndex(text);
            foreach (var edit in edits!.AsArray().OrderByDescending(e => (int)e!["range"]!["start"]!["line"]!).ThenByDescending(e => (int)e!["range"]!["start"]!["character"]!))
            {
                var s = index.Offset((int)edit!["range"]!["start"]!["line"]!, (int)edit["range"]!["start"]!["character"]!);
                var e = index.Offset((int)edit["range"]!["end"]!["line"]!, (int)edit["range"]!["end"]!["character"]!);
                text = text[..s] + (string)edit["newText"]! + text[e..];
            }

            result[name2] = text;
        }

        return result;
    }
}

public class NestedRequireTests
{
    private const string Mod = "(module acme.strings (export foo))\n(defn foo [s] s)\n";

    [Theory]
    [InlineData("(when true (require acme.strings :refer (foo)))\n(foo 1)\n")]
    [InlineData("(do (if true (require acme.strings :refer (foo)) nil))\n(foo 1)\n")]
    [InlineData("(unless false\n  (require acme.strings :refer (foo)))\n(foo 1)\n")]
    public void ARequireInsideWhenOrDoIsFollowed(string user)
    {
        using var ws = new TempWorkspace(("mod.lsp", Mod), ("user.lsp", user));
        using var client = Ws.Start(ws, "user.lsp");
        var line = user.Split('\n').Length - 2;
        Assert.Equal("mod.lsp:1:6", Ws.Where(client.Request("textDocument/definition", Ws.At(ws, "user.lsp", line, 2))["result"]!));
    }

    [Fact]
    public void ARequireInsideAFunctionBodyIsScopedToIt()
    {
        const string user = "(defn f [] (require acme.strings :refer (foo)) (foo 1))\n(foo 2)\n";
        using var ws = new TempWorkspace(("mod.lsp", Mod), ("user.lsp", user));
        using var client = Ws.Start(ws, "user.lsp");
        Assert.Null(client.Request("textDocument/definition", Ws.At(ws, "user.lsp", 1, 2))["result"]);
    }

    [Fact]
    public void RenameReachesANestedRequire()
    {
        const string user = "(when true (require acme.strings :refer (foo)))\n(foo 1)\n";
        using var ws = new TempWorkspace(("mod.lsp", Mod), ("user.lsp", user));
        using var client = Ws.Start(ws, "mod.lsp", "user.lsp");
        var result = Ws.Rename(client, ws, "mod.lsp", 1, 7, "bar");
        Assert.Equal("(when true (require acme.strings :refer (bar)))\n(bar 1)\n", result["user.lsp"]);
    }
}

public class ReExportTests
{
    private const string Base = "(module a.base (export foo))\n(defn foo [s] s)\n";
    private const string Mid = "(module a.mid (export foo))\n(require a.base :refer (foo))\n";
    private const string User = "(require a.mid :refer (foo))\n(foo 1)\n";
    private const string Aliased = "(require a.mid :as m)\n(m/foo 1)\n";

    private static TempWorkspace Files() =>
        new(("base.lsp", Base), ("mid.lsp", Mid), ("user.lsp", User), ("aliased.lsp", Aliased));

    [Theory]
    [InlineData("user.lsp", 1, 2)]
    [InlineData("user.lsp", 0, 24)]
    [InlineData("aliased.lsp", 1, 4)]
    public void DefinitionFollowsAReExportToTheDefiningFile(string file, int line, int character)
    {
        using var ws = Files();
        using var client = Ws.Start(ws, file);
        Assert.Equal("base.lsp:1:6", Ws.Where(client.Request("textDocument/definition", Ws.At(ws, file, line, character))["result"]!));
    }

    [Fact]
    public void HoverShowsTheDefinitionBehindAReExport()
    {
        using var ws = Files();
        using var client = Ws.Start(ws, "user.lsp");
        Assert.Contains("(defn foo [s]", (string?)client.Request("textDocument/hover", Ws.At(ws, "user.lsp", 1, 2))["result"]?["contents"]?["value"]);
    }

    [Fact]
    public void ReferencesFromTheDefinitionReachThroughTheReExporter()
    {
        using var ws = Files();
        using var client = Ws.Start(ws, "base.lsp", "mid.lsp", "user.lsp", "aliased.lsp");
        var found = Ws.Refs(client, ws, "base.lsp", 1, 7);
        Assert.Contains("user.lsp:1:1", found);
        Assert.Contains("aliased.lsp:1:3", found);
        Assert.Contains("mid.lsp:0:22", found); // the export list
        Assert.Contains("mid.lsp:1:24", found); // the :refer list
        Assert.Contains("user.lsp:0:23", found);
    }

    [Fact]
    public void RenameEditsTheReExporterAndItsImporters()
    {
        using var ws = Files();
        using var client = Ws.Start(ws, "base.lsp", "mid.lsp", "user.lsp", "aliased.lsp");
        var result = Ws.Rename(client, ws, "user.lsp", 1, 2, "bar");
        Assert.Equal("(module a.base (export bar))\n(defn bar [s] s)\n", result["base.lsp"]);
        Assert.Equal("(module a.mid (export bar))\n(require a.base :refer (bar))\n", result["mid.lsp"]);
        Assert.Equal("(require a.mid :refer (bar))\n(bar 1)\n", result["user.lsp"]);
        Assert.Equal("(require a.mid :as m)\n(m/bar 1)\n", result["aliased.lsp"]);
    }

    [Fact]
    public void RenamingBehindARenameOnTheWayOutLeavesTheLocalNameAlone()
    {
        const string mid = "(module a.mid (export bar))\n(require a.base :refer (foo) :rename ((foo bar)))\n";
        using var ws = new TempWorkspace(("base.lsp", Base), ("mid.lsp", mid), ("user.lsp", "(require a.mid :refer (bar))\n(bar 1)\n"));
        using var client = Ws.Start(ws, "base.lsp", "mid.lsp", "user.lsp");
        Assert.Equal("base.lsp:1:6", Ws.Where(client.Request("textDocument/definition", Ws.At(ws, "user.lsp", 1, 2))["result"]!));
        var result = Ws.Rename(client, ws, "base.lsp", 1, 7, "baz");
        Assert.Equal("(module a.mid (export bar))\n(require a.base :refer (baz) :rename ((baz bar)))\n", result["mid.lsp"]);
        Assert.False(result.ContainsKey("user.lsp"));
    }

    [Fact]
    public void CompletionOffersAReExportedNameAfterTheAlias()
    {
        using var ws = Files();
        const string text = "(require a.mid :as m)\n(m/f)\n";
        ws.Write("typing.lsp", text);
        using var client = Ws.Start(ws, "typing.lsp");
        var items = client.Request("textDocument/completion", Ws.At(ws, "typing.lsp", 1, 4))["result"]!["items"]!.AsArray();
        Assert.Contains(items, i => (string?)i!["label"] == "m/foo");
    }

    [Fact]
    public void AReExportCycleIsNotFollowedForever()
    {
        using var ws = new TempWorkspace(
            ("a.lsp", "(module cyc.a (export foo))\n(require cyc.b :refer (foo))\n"),
            ("b.lsp", "(module cyc.b (export foo))\n(require cyc.a :refer (foo))\n(foo 1)\n"));
        using var client = Ws.Start(ws, "b.lsp");
        client.Request("textDocument/definition", Ws.At(ws, "b.lsp", 2, 2));
        Ws.Refs(client, ws, "b.lsp", 2, 2);
    }
}

public class LoadTests
{
    private const string Util = "(defn helper [s] s)\n";
    private const string Main = "(load \"util.lsp\")\n(helper 1)\n";

    [Fact]
    public void DefinitionAndHoverFollowALoadedFile()
    {
        using var ws = new TempWorkspace(("util.lsp", Util), ("main.lsp", Main));
        using var client = Ws.Start(ws, "main.lsp");
        Assert.Equal("util.lsp:0:6", Ws.Where(client.Request("textDocument/definition", Ws.At(ws, "main.lsp", 1, 2))["result"]!));
        Assert.Contains("(defn helper [s]", (string?)client.Request("textDocument/hover", Ws.At(ws, "main.lsp", 1, 2))["result"]?["contents"]?["value"]);
    }

    [Fact]
    public void ALoadIsFollowedInAFolderBelowAndInsideWhen()
    {
        using var ws = new TempWorkspace(("lib/util.lsp", Util), ("main.lsp", "(when true (load \"lib/util.lsp\"))\n(helper 1)\n"));
        using var client = Ws.Start(ws, "main.lsp");
        Assert.Equal("util.lsp:0:6", Ws.Where(client.Request("textDocument/definition", Ws.At(ws, "main.lsp", 1, 2))["result"]!));
    }

    [Fact]
    public void ALoadIsOnlyLookedForBesideTheFileThatAsks()
    {
        using var ws = new TempWorkspace(("util.lsp", Util), ("sub/main.lsp", Main));
        using var client = Ws.Start(ws, "sub/main.lsp");
        Assert.Null(client.Request("textDocument/definition", Ws.At(ws, "sub/main.lsp", 1, 2))["result"]);
    }

    [Fact]
    public void AFileLoadedByALoadedFileIsFollowed()
    {
        using var ws = new TempWorkspace(("base.lsp", Util), ("util.lsp", "(load \"base.lsp\")\n"), ("main.lsp", Main));
        using var client = Ws.Start(ws, "main.lsp");
        Assert.Equal("base.lsp:0:6", Ws.Where(client.Request("textDocument/definition", Ws.At(ws, "main.lsp", 1, 2))["result"]!));
    }

    [Fact]
    public void ReferencesAndRenameReachTheLoadingFiles()
    {
        using var ws = new TempWorkspace(("util.lsp", Util), ("main.lsp", Main));
        using var client = Ws.Start(ws, "util.lsp", "main.lsp");
        Assert.Contains("main.lsp:1:1", Ws.Refs(client, ws, "util.lsp", 0, 10));
        var result = Ws.Rename(client, ws, "main.lsp", 1, 2, "aid");
        Assert.Equal("(defn aid [s] s)\n", result["util.lsp"]);
        Assert.Equal("(load \"util.lsp\")\n(aid 1)\n", result["main.lsp"]);
    }

    [Fact]
    public void ALoadedModuleIsNotFollowed()
    {
        using var ws = new TempWorkspace(("util.lsp", "(module u (export helper))\n(defn helper [s] s)\n"), ("main.lsp", Main));
        using var client = Ws.Start(ws, "main.lsp");
        Assert.Null(client.Request("textDocument/definition", Ws.At(ws, "main.lsp", 1, 2))["result"]);
    }

    [Fact]
    public void CompletionOffersNamesOfALoadedFile()
    {
        using var ws = new TempWorkspace(("util.lsp", Util), ("main.lsp", "(load \"util.lsp\")\n(hel)\n"));
        using var client = Ws.Start(ws, "main.lsp");
        var items = client.Request("textDocument/completion", Ws.At(ws, "main.lsp", 1, 4))["result"]!["items"]!.AsArray();
        Assert.Contains(items, i => (string?)i!["label"] == "helper");
    }

    private static string[] Undefined(TempWorkspace ws, string file, string text)
    {
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf(file), text);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (string?)d!["code"] == "undefined-symbol").Select(d => (string)d!["message"]!)];
    }

    [Fact]
    public void NamesFromALoadedFileAreKnownAndOthersStillReported()
    {
        using var ws = new TempWorkspace(("util.lsp", Util));
        var found = Undefined(ws, "main.lsp", "(load \"util.lsp\")\n(helper 1)\n(nowhere 2)\n");
        Assert.Equal(["'nowhere' is not defined"], found);
    }

    [Fact]
    public void ALoadWhoseFileIsComputedTurnsTheCheckOff()
    {
        using var ws = new TempWorkspace(("util.lsp", Util));
        Assert.Empty(Undefined(ws, "main.lsp", "(def f \"util.lsp\")\n(load f)\n(nowhere 2)\n"));
        Assert.Empty(Undefined(ws, "main.lsp", "(load \"missing.lsp\")\n(nowhere 2)\n"));
        Assert.Empty(Undefined(ws, "main.lsp", "(defn go [] (load \"util.lsp\"))\n(nowhere 2)\n"));
    }

    [Fact]
    public void ALoadInEachBranchOfAConditionalKnowsTheNamesOfBothAndNeverFlagsEither()
    {
        using var ws = new TempWorkspace(("win.lsp", "(defn win-helper [] 1)"), ("unix.lsp", "(defn unix-helper [] 2)"));
        var found = Undefined(ws, "main.lsp",
            "(if true (load \"win.lsp\") (load \"unix.lsp\"))\n(win-helper)\n(unix-helper)\n(nowhere 2)\n");
        Assert.Equal(["'nowhere' is not defined"], found);
    }
}

public class RenamedImportLocalTests
{
    private const string Mod = "(module acme.strings (export foo))\n(defn foo [s] s)\n";
    private const string User = "(require acme.strings :refer (foo) :rename ((foo barbaz)))\n(foo 1)\n(barbaz 2)\n(barbaz 3)\n";

    private static TempWorkspace Files() => new(("mod.lsp", Mod), ("user.lsp", User), ("other.lsp", "(require acme.strings :refer (foo))\n(foo 1)\n"));

    [Theory]
    [InlineData(2, 2)] // a use
    [InlineData(0, 52)] // the local name where :rename writes it
    public void RenamingTheLocalNameChangesItsUsesAndNotTheOriginal(int line, int character)
    {
        using var ws = Files();
        using var client = Ws.Start(ws, "mod.lsp", "user.lsp", "other.lsp");
        var result = Ws.Rename(client, ws, "user.lsp", line, character, "qux");
        Assert.Equal(["user.lsp"], result.Keys);
        Assert.Equal("(require acme.strings :refer (foo) :rename ((foo qux)))\n(foo 1)\n(qux 2)\n(qux 3)\n", result["user.lsp"]);
    }

    [Fact]
    public void ReferencesOfTheLocalNameAreItsWritings()
    {
        using var ws = Files();
        using var client = Ws.Start(ws, "mod.lsp", "user.lsp", "other.lsp");
        Assert.Equal(["user.lsp:0:49", "user.lsp:2:1", "user.lsp:3:1"], Ws.Refs(client, ws, "user.lsp", 2, 2));
    }

    [Fact]
    public void ReferencesOfTheOriginalIncludeTheLocalUsesButRenameLeavesThem()
    {
        using var ws = Files();
        using var client = Ws.Start(ws, "mod.lsp", "user.lsp", "other.lsp");
        var found = Ws.Refs(client, ws, "mod.lsp", 1, 7);
        Assert.Contains("user.lsp:2:1", found);
        Assert.Contains("user.lsp:3:1", found);
        var result = Ws.Rename(client, ws, "mod.lsp", 1, 7, "bar");
        Assert.Equal("(require acme.strings :refer (bar) :rename ((bar barbaz)))\n(foo 1)\n(barbaz 2)\n(barbaz 3)\n", result["user.lsp"]);
    }

    [Fact]
    public void ALocalNameThatTheModuleExportsAgainIsRenamedForItsImporters()
    {
        const string mid = "(module a.mid (export barbaz))\n(require acme.strings :refer (foo) :rename ((foo barbaz)))\n(barbaz 1)\n";
        using var ws = new TempWorkspace(("mod.lsp", Mod), ("mid.lsp", mid), ("top.lsp", "(require a.mid :refer (barbaz))\n(barbaz 2)\n"));
        using var client = Ws.Start(ws, "mod.lsp", "mid.lsp", "top.lsp");
        var result = Ws.Rename(client, ws, "mid.lsp", 2, 2, "qux");
        Assert.Equal("(module a.mid (export qux))\n(require acme.strings :refer (foo) :rename ((foo qux)))\n(qux 1)\n", result["mid.lsp"]);
        Assert.Equal("(require a.mid :refer (qux))\n(qux 2)\n", result["top.lsp"]);
        Assert.False(result.ContainsKey("mod.lsp"));
    }
}

public class SharedLoadedFileRenameTests
{
    private const string Shared = "(defn run [] (hook))\n";
    private const string One = "(defn hook [] 1)\n(load \"shared.lsp\")\n(run)\n";
    private const string Two = "(defn hook [] 2)\n(load \"shared.lsp\")\n(run)\n";

    [Fact]
    public void RenamingWhatASharedFileUsesIsRefusedWhereAnotherProgramDefinesTheNameToo()
    {
        using var ws = new TempWorkspace(("shared.lsp", Shared), ("one.lsp", One), ("two.lsp", Two));
        using var client = Ws.Start(ws, "shared.lsp", "one.lsp", "two.lsp");
        var p = Ws.At(ws, "one.lsp", 0, 7);
        p["newName"] = "greet";
        var error = (string?)client.Request("textDocument/rename", p)["error"]?["message"];
        Assert.Equal("Cannot rename 'hook' to 'greet': shared.lsp uses 'hook', and two.lsp, which loads shared.lsp, "
            + "gets a different 'hook', so renaming it would break two.lsp; rename that one by hand, or give one of them another name first", error);
    }

    [Fact]
    public void AProgramFurtherUpThatGetsTheNameFromAnotherFileAlsoCounts()
    {
        using var ws = new TempWorkspace(("shared.lsp", Shared), ("one.lsp", One), ("hooks.lsp", "(defn hook [] 2)\n"),
            ("middle.lsp", "(load \"shared.lsp\")\n"), ("two.lsp", "(load \"hooks.lsp\")\n(load \"middle.lsp\")\n(run)\n"));
        using var client = Ws.Start(ws, "one.lsp");
        var p = Ws.At(ws, "one.lsp", 0, 7);
        p["newName"] = "greet";
        Assert.Contains("two.lsp, which loads shared.lsp", (string?)client.Request("textDocument/rename", p)["error"]?["message"]);
    }

    [Fact]
    public void ProgramsThatShareOneDefinitionAreAllRenamed()
    {
        using var ws = new TempWorkspace(("shared.lsp", Shared), ("hooks.lsp", "(defn hook [] 1)\n"),
            ("one.lsp", "(load \"hooks.lsp\")\n(load \"shared.lsp\")\n(hook)\n"),
            ("two.lsp", "(load \"hooks.lsp\")\n(load \"shared.lsp\")\n(run)\n"));
        using var client = Ws.Start(ws, "hooks.lsp");
        var result = Ws.Rename(client, ws, "hooks.lsp", 0, 7, "greet");
        Assert.Equal("(defn run [] (greet))\n", result["shared.lsp"]);
        Assert.Equal("(load \"hooks.lsp\")\n(load \"shared.lsp\")\n(greet)\n", result["one.lsp"]);
    }

    [Fact]
    public void RenameReachesAFileLoadedThroughOneThatDoesNotWriteTheName()
    {
        using var ws = new TempWorkspace(("top.lsp", "(def x 1)\n(load \"middle.lsp\")\n"),
            ("middle.lsp", "(load \"bottom.lsp\")\n"), ("bottom.lsp", "(print x)\n"));
        using var client = Ws.Start(ws, "top.lsp");
        Assert.Equal("(print total)\n", Ws.Rename(client, ws, "top.lsp", 0, 5, "total")["bottom.lsp"]);
    }
}
