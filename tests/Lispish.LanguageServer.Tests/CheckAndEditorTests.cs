using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary><c>lispish check</c> and the editor report the same errors and warnings of the same files.</summary>
public class CheckAndEditorTests
{
    private const string Shapes = """
        (module shapes (export area unit double))
        (define (area w h) (* w h))
        (define unit 1)
        (defmacro double (x) `(+ ,x ,x))
        """;

    private const string App = """
        (require shapes :refer (area unit double) :as s)
        (define v 1)
        (area unit)
        (s/area 1 2 3)
        (double 1 2)
        (if)
        (define 1 2)
        (define (f) (await (task-delay 1)))
        (nowhere v)
        (first 1 2)
        (s/missing)
        (new System.Nope)
        """;

    [Fact]
    public void OfAFolder() => Same(("shapes.lsp", Shapes), ("app.lsp", App));

    [Fact]
    public void OfAProject() => Same(("project.lsp", "(project app (version \"1.0.0\"))"), ("shapes.lsp", Shapes),
        ("app.lsp", App));

    [Fact]
    public void OfTextThatDoesNotRead() => Same(("app.lsp", "(define (f x)\n  (+ x 1)\n(f 1)"));

    // check reads a project file and does not look through it, so the editor has nothing to say of a good one.
    [Fact]
    public void TheEditorSaysNothingOfAProjectFile()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open("file:///project.lsp",
            "(project todo\n  (:lispish \"0.4\")\n  (:packages (\"Humanizer.Core\" \"2.14.1\"))\n  (:main \"app.lsp\"))");
        var published = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray();
        Assert.Empty(published.Where(d => (int?)d!["severity"] <= 2).Select(d => (string?)d!["message"]));
    }

    private static void Same(params (string File, string Text)[] files)
    {
        using var ws = new TempWorkspace(files);
        var check = Server.ForCheck(() => new Evaluator());
        check.Folder(ws.Path);
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        var reported = 0;
        foreach (var (file, text) in files.Where(f => f.File != "project.lsp"))
        {
            var (_, findings) = check.Check(System.IO.Path.Combine(ws.Path, file));
            var index = new TextIndex(text);
            var checking = findings.Where(f => f.Severity <= 2)
                .Select(f => $"{index.PositionOf(f.Range.Start)} {f.Severity} {f.Code} {f.Message.Split('\n')[0]}");
            client.Open(ws.UriOf(file), text);
            var editing = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
                .Where(d => (int?)d!["severity"] <= 2)
                .Select(d => $"({(int?)d!["range"]!["start"]!["line"]}, {(int?)d["range"]!["start"]!["character"]}) "
                    + $"{(int?)d["severity"]} {(string?)d["code"]} {((string?)d["message"])!.Split('\n')[0]}");

            var expected = checking.Order().ToList();
            Assert.Equal(expected, editing.Order().ToList());
            reported += expected.Count;
        }

        Assert.NotEqual(0, reported);
    }
}
