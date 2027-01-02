namespace Lispish.Playground.Tests;

// A session that is kept, as the web REPL keeps one.
public class ReplTests
{
    private readonly List<PlaygroundOutput> _output = [];
    private readonly PlaygroundSession _session;

    public ReplTests() => _session = new PlaygroundSession(_output.Add);

    private async Task<string[]> Run(string source)
    {
        _output.Clear();
        await _session.RunAsync(source);
        return [.. _output.Select(o => o.Text)];
    }

    [Fact]
    public async Task ShowMermaid_IsRichWithTheSourceAsItsFallback()
    {
        await Run("(show-mermaid \"graph TD; A-->B\")");
        var shown = Assert.Single(_output);
        Assert.True(shown.Kind == OutputKind.Rich, shown.Text);
        Assert.Equal("text/vnd.mermaid", shown.MediaType);
        Assert.Equal("graph TD; A-->B", shown.Text);
        Assert.Null(shown.UpdateId);
        Assert.Equal("graph TD; A-->B", shown.Bundle["text/vnd.mermaid"]);
        Assert.Equal("graph TD; A-->B", shown.Bundle["text/plain"]);
    }

    [Fact]
    public async Task Display_CarriesTheMediaTypeAndTheSameTextAsFallback()
    {
        await Run("(display \"text/html\" \"<b>hi</b>\")");
        var shown = Assert.Single(_output);
        Assert.Equal("text/html", shown.MediaType);
        Assert.Equal("<b>hi</b>", shown.Text);
    }

    [Fact]
    public async Task ADisplayableOfYourOwn_ShowsEveryEntryOfItsBundle()
    {
        await Run("""
            (defrecord chart [n])
            (extend chart Displayable
              (display-bundle [c] {"text/plain" "a chart" "text/html" "<i>chart</i>"}))
            """);
        _output.Clear();
        await Run("(chart 3)");
        var shown = Assert.Single(_output);
        Assert.True(shown.Kind == OutputKind.Rich, shown.Text);
        Assert.Equal("text/html", shown.MediaType);
        Assert.Equal("a chart", shown.Text);
        Assert.Equal(2, shown.Bundle.Count);
    }

    [Fact]
    public async Task UpdateDisplay_CarriesAnIdThatReplacesEarlierOutput()
    {
        await Run("(update-display \"g\" (show-mermaid \"graph TD; A-->B\"))");
        Assert.Equal("g", Assert.Single(_output).UpdateId);
    }

    [Fact]
    public async Task DisplayBang_ShowsWhileTheProgramRunsAndReplacesById()
    {
        await Run("(display! (update-display \"g\" (show-mermaid \"graph TD; A-->B\")))\n(display! (update-display \"g\" (show-mermaid \"graph TD; B-->C\")))");
        var rich = _output.Where(o => o.Kind == OutputKind.Rich).ToList();
        Assert.Equal(2, rich.Count);
        Assert.All(rich, o => Assert.Equal("g", o.UpdateId));
        Assert.Equal("graph TD; B-->C", rich[1].Text);
    }

    [Fact]
    public async Task ABundleWithoutPlainText_IsAnError()
    {
        await Run("(defrecord bad [])\n(extend bad Displayable (display-bundle [b] {\"text/html\" \"x\"}))\n(bad)");
        Assert.Equal(OutputKind.Error, _output.Last().Kind);
        Assert.Contains("text/plain", _output.Last().Text);
    }

    [Fact]
    public async Task AGoBlockThatFailsUnseen_IsToldOfShortly()
    {
        var told = new TaskCompletionSource<PlaygroundOutput>();
        var session = new PlaygroundSession(o => { if (o.Kind == OutputKind.Error) told.TrySetResult(o); });
        await session.RunAsync("(go (first 5))");
        var said = await told.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.StartsWith("A go block failed and nothing was waiting for it:", said.Text);
    }

    [Fact]
    public async Task OrdinaryValues_AreStillValues()
    {
        await Run("(+ 1 2)");
        var shown = Assert.Single(_output);
        Assert.Equal(OutputKind.Value, shown.Kind);
        Assert.Equal("3", shown.Text);
    }

    private static string Numbers(int from, int to) => string.Join(" ", Enumerable.Range(from, to - from + 1));

    [Theory]
    [InlineData("(?System.Environment.CurrentDirectory.Le")]
    [InlineData("(System.Environment.CurrentDirectory?.Le")]
    [InlineData("(?name.Le")]
    [InlineData("(name?.Le")]
    [InlineData("($ \"in {name?.Le")]
    public async Task Complete_FollowsAChainOfMembers(string source)
    {
        await Run("(def name \"abc\")");
        var found = _session.Complete(source, source.Length);
        Assert.Contains("Length", found.Items);
        Assert.Equal(source.Length - 2, found.Start);
    }

    [Fact]
    public async Task Complete_OffersWhatTheSessionHasDefined()
    {
        await Run("(def frobnicate 1)");
        var found = _session.Complete("(frob", 5);
        Assert.Equal(1, found.Start);
        Assert.Equal(["frobnicate"], found.Items);
    }

    [Fact]
    public async Task Complete_SaysWhatADefinedFunctionDoes()
    {
        await Run("(defn frobnicate\n  \"Frobs x.\\nAt length.\"\n  [x] x)");
        var found = _session.Complete("(frob", 5);
        Assert.Equal("(frobnicate x) - Frobs x.", found.Detail(0));
    }

    [Theory]
    [InlineData(50)]
    [InlineData(-1)]
    public async Task Complete_TakesACursorOutsideTheTextAsItsNearestEnd(int cursor)
    {
        await Run("(defn frobnicate [x] x)");
        var at = _session.Complete("(frob", Math.Clamp(cursor, 0, 5));
        var found = _session.Complete("(frob", cursor);
        Assert.Equal((at.Start, at.Items.Count), (found.Start, found.Items.Count));
        Assert.Equal(_session.Signature("(frobnicate ", Math.Clamp(cursor, 0, 12))?.Label, _session.Signature("(frobnicate ", cursor)?.Label);
    }

    [Fact]
    public async Task Complete_SaysWhatKindEachIs()
    {
        await Run("(defn frobnicate [x] x)");
        Assert.Equal("function", _session.Complete("(frob", 5).Kind(0));
        Assert.Equal("local", _session.Complete("(defn f [frobs] (frob", 21).Kind(0));
    }

    [Fact]
    public async Task Help_GivesAllThatIsWrittenOfAName()
    {
        await Run("(defn frobnicate\n  \"Frobs x.\\nAt length.\"\n  [x] x)");
        var help = _session.Help("frobnicate", "", 0)!;
        Assert.Equal(new NameHelp("(frobnicate x)", "function", "Frobs x.\nAt length.", null), help with { Types = null });
        Assert.StartsWith("Returns: unknown until it runs", help.Types);
        Assert.Null(_session.Help("not-a-name", "", 0));
    }

    [Fact]
    public async Task Help_AndSignature_ShowWhatIsWorkedOut()
    {
        const string cost = "(defn order-cost [(cups :type Integer)] (* cups 3))";
        const string typed = cost + "\n(order-cost ";
        Assert.Equal("Returns Integer.", _session.Signature(typed, typed.Length)!.Result);
        Assert.Equal("Returns Integer.", _session.Help("order-cost", typed, typed.Length - 3)!.Types);

        await Run(cost);
        Assert.Equal("Returns Integer.", _session.Signature("(order-cost ", 12)!.Result);
        Assert.Equal("Returns Integer.", _session.Help("order-cost", "", 0)!.Types);

        const string total = "(defn total [(n :type Integer)] (order-cost n))\n(total ";
        Assert.Equal("Returns Integer.", _session.Signature(total, total.Length)!.Result);
    }

    [Fact]
    public async Task Signature_ShowsTheCallAtTheCursor_IncludingWhatTheSessionDefined()
    {
        await Run("(defn frobnicate [x y] x)");
        var help = _session.Signature("(frobnicate 1 ", 14)!;
        Assert.Equal("(frobnicate x y)", help.Label);
        Assert.Equal(1, help.Active);
        Assert.Null(_session.Signature("(frobnicate 1) ", 15));
    }

    [Fact]
    public void Complete_CanOfferEverything_BeforeAnythingIsTyped()
    {
        Assert.Empty(_session.Complete("(", 1).Items);
        Assert.Contains("filter", _session.Complete("(", 1, all: true).Items);
    }

    [Fact]
    public void Complete_SaysWhatABuiltInDoes() =>
        Assert.StartsWith("(filter pred coll) - ", _session.Complete("(filte", 6).Detail(0));

    [Fact]
    public void Complete_OffersTheReplCommands_OnlyAtTheStartOfAForm() =>
        Assert.Contains("in-module", _session.Complete("(in-m", 5).Items);

    [Fact]
    public async Task DefinitionsAreKept()
    {
        await Run("(def x 1)");
        Assert.Equal(["1"], await Run("x"));
    }

    [Fact]
    public async Task More_ShowsTheNextPage()
    {
        await Run($"'({Numbers(1, 60)})");
        Assert.Equal([$" {Numbers(51, 60)})"], await Run(" (more) "));
        Assert.Equal(["Nothing more to show."], await Run("(more)"));
    }

    [Fact]
    public async Task Clear_AsksForTheScreenToBeCleared()
    {
        await Run("(clear)");
        Assert.Equal([new PlaygroundOutput(OutputKind.Clear, "")], _output);
    }

    [Theory]
    [InlineData("more")]
    [InlineData("clear")]
    [InlineData("in-module")]
    public async Task AFunctionOfTheUsersNamedAsACommand_IsCalled(string name)
    {
        await Run($"(defn {name} [] 42)");
        Assert.Equal(["42"], await Run($"({name})"));
    }

    [Fact]
    public async Task InModule_EntersAndLeavesAModule()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "shapes.lsp");
        await File.WriteAllTextAsync(file, "(module shapes (export))\n(def secret 42)", TestContext.Current.CancellationToken);
        await Run($"(require \"{file.Replace("\\", "\\\\")}\")");

        await Run("(in-module shapes)");
        Assert.Equal("shapes", _session.ModuleName);
        Assert.Equal(["42"], await Run("secret"));

        await Run("(in-module)");
        Assert.Null(_session.ModuleName);
        Assert.Equal(OutputKind.Error, (await Run("secret"), _output[0].Kind).Kind);
    }

    [Fact]
    public async Task InModule_OfOneThatIsNotLoaded_IsAnError()
    {
        Assert.Equal(["error: in-module: no module named nope has been loaded"], await Run("(in-module nope)"));
        Assert.Null(_session.ModuleName);
    }

    [Fact]
    public async Task Reset_ForgetsEverything()
    {
        await Run($"(def x 1) '({Numbers(1, 60)})");
        _session.Reset();

        Assert.Equal(["Nothing more to show."], await Run("(more)"));
        Assert.StartsWith("error: Unbound symbol", Assert.Single(await Run("x")));
    }

    [Fact]
    public async Task Reset_SilencesWhatWasLeftRunning()
    {
        await Run("""
            (defn-async later []
              (await (System.Threading.Tasks.Task:Delay 50))
              (System.Console:WriteLine "late"))
            (def task (later))
            """);
        _session.Reset();
        _output.Clear();

        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Empty(_output);
    }

    [Theory]
    [InlineData("(+ 1", true)]
    [InlineData("\"open", true)]
    [InlineData("#| open", true)]
    [InlineData("(defn f [x]\n  x)", false)]
    [InlineData(")", false)] // a mistake, which running it reports
    [InlineData("", false)]
    public void InputThatNeedsMoreLines_IsRecognised(string source, bool incomplete) =>
        Assert.Equal(incomplete, PlaygroundSession.IsIncomplete(source));
}
