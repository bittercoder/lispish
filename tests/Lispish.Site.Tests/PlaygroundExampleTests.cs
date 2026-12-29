using Lispish.Playground;

namespace Lispish.Site.Tests;

public class PlaygroundExampleTests
{
    private const string Card = ";; title: T\n;; topic: Data\n;; description: D\n;; icon: i.svg\n\n";

    private static IReadOnlyList<PlaygroundExample> Load(params (string Name, string Text)[] files)
    {
        var folder = Directory.CreateTempSubdirectory("lispish-examples").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "icons"));
            File.WriteAllText(Path.Combine(folder, "icons", "i.svg"), "<svg/>\n");
            foreach (var (name, text) in files) File.WriteAllText(Path.Combine(folder, name), text);
            return PlaygroundExamples.Load(folder);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheHeadingsDescribeTheProgram_WhichIsKeptWithoutThem()
    {
        var examples = Load(
            ("20-second.lsp", Card + "; a comment\n(+ 1 2)\n"),
            ("10-first.lsp", ";; title: One\n;; starter: lists\n;; watch: (a)\n;; watch: (b)\n\n(a)\n"));

        Assert.Equal(["first", "second"], examples.Select(e => e.Id));
        Assert.Equal("(a)", examples[0].Code);
        Assert.Equal(["(a)", "(b)"], examples[0].Watches);
        Assert.Equal("; a comment\n(+ 1 2)", examples[1].Code);
        Assert.Equal("<svg/>", examples[1].Icon);
    }

    [Theory]
    [InlineData(";; titel: T\n\n1", "a.lsp:1: ';; titel: T' is not a heading. Write ;; then one of title, starter, topic, description, icon, watch, a colon and the value")]
    [InlineData(";; title: T\n;; title: U\n\n1", "a.lsp:2: title is written twice. Keep one")]
    [InlineData(";; title: T\n1", "a.lsp:2: leave a blank line between the headings and the program")]
    [InlineData(";; title: T\n\n1", "a.lsp: the topic heading is missing. Add a line such as ;; topic: ...")]
    [InlineData(";; title: T\n;; topic: Data\n;; description: D\n;; icon: no.svg\n\n1", "a.lsp: there is no icons/no.svg. Add the drawing, or name one that is there")]
    public void AFileWrittenWrongly_SaysWhatToChange(string text, string message) =>
        Assert.Equal(message, Assert.Throws<SiteException>(() => Load(("a.lsp", text))).Message);

    [Fact]
    public void AProgramOverTheLimit_IsRefused() =>
        Assert.StartsWith("a.lsp: the program has 15 lines, and an example may have 14.",
            Assert.Throws<SiteException>(() => Load(("a.lsp", Card + string.Join("\n", Enumerable.Repeat("1", 15))))).Message);

    [Fact]
    public void TwoExamplesOfOneName_AreRefused() =>
        Assert.Contains("two examples are called a.",
            Assert.Throws<SiteException>(() => Load(("1-a.lsp", Card + "1"), ("2-a.lsp", Card + "1"))).Message);

    // The one with a typo is there for its error to be seen.
    [Fact]
    public async Task EveryExampleOfTheRepository_LoadsAndRuns()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Lispish.slnx"))) root = root.Parent;
        var failed = new List<string>();

        foreach (var example in PlaygroundExamples.Load(Path.Combine(root.FullName, "examples", "playground")))
        {
            var output = new List<PlaygroundOutput>();
            await PlaygroundSession.RunOnceAsync(example.Code, output.Add);
            // The supervisor's example crashes a process on purpose.
            if (output.Any(o => o.Kind == OutputKind.Error && !o.Text.StartsWith("Process #<pid", StringComparison.Ordinal)))
                failed.Add(example.Id);
        }

        Assert.Equal(["errors"], failed);
    }
}
