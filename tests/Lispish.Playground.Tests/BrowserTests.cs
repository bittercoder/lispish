namespace Lispish.Playground.Tests;

// What a browser cannot do, and what it needs done for it.
public class BrowserTests
{
    private static async Task<string> Run(string source)
    {
        var output = new List<PlaygroundOutput>();
        await PlaygroundSession.RunOnceAsync(source, output.Add);
        return output[^1].Text;
    }

    [Theory]
    [InlineData("(package \"Humanizer\" \"3.0.1\")", "package")]
    [InlineData("(service System.Text.StringBuilder)", "service")]
    [InlineData("(serve)", "serve")]
    [InlineData("(serve :urls \"http://localhost:5000\")", "serve")]
    [InlineData("(configure-services (fn [services] services))", "configure-services")]
    [InlineData("(configure-app (fn [app] app))", "configure-app")]
    [InlineData("(defendpoints Todos (get \"/todos\" [] System.String \"none\"))", "defendpoints")]
    public async Task WhatNeedsMoreThanABrowser_SaysSo(string source, string name) =>
        Assert.StartsWith($"error: {name} is not available in the browser", await Run(source));

    // The plain lispish program cannot serve HTTP either, so the message must not send the reader to it.
    [Theory]
    [InlineData("(package \"Humanizer\" \"3.0.1\")", "Run this with lispish on your own machine")]
    [InlineData("(serve)", "Run this with lispish-web on your own machine")]
    [InlineData("(defendpoints Todos)", "Run this with lispish-web on your own machine")]
    public async Task WhatNeedsMoreThanABrowser_NamesTheProgramThatHasIt(string source, string advice) =>
        Assert.Contains(advice, await Run(source));

    [Theory]
    [InlineData("(service System.Text.StringBuilder)")]
    [InlineData("(defendpoints Todos (get \"/todos\" [] System.String \"none\"))")]
    public async Task WhatNeedsMoreThanABrowser_IsMarkedWhereItWasWritten(string source)
    {
        var shown = await Run(source);
        Assert.Contains("input:1:1\n", shown);
        Assert.Contains($"1 │ {source}\n", shown);
        Assert.DoesNotContain("defmacro", shown);
    }

    [Theory]
    [InlineData("(require \"other.lsp\")")]
    [InlineData("(load \"other.lsp\")")]
    [InlineData("(require lispish.frames :as f)\n(f/read \"nowhere.csv\")")]
    [InlineData("(System.IO.File:ReadAllText \"data.txt\")")]
    public async Task AMissingFile_IsSaidToBeBecauseTheBrowserHasNone(string source) =>
        Assert.EndsWith("\nThe browser has none of your files. Run this with lispish on your own machine to read them.",
            await Run(source));

    [Fact]
    public async Task AssembliesCanBeLoadedAhead_SoThatTheirTypesAreFound()
    {
        PlaygroundSession.LoadAssemblies("System.Private.Xml.Linq", "No.Such.Assembly");

        Assert.Contains(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "System.Private.Xml.Linq");
        Assert.Equal("\"a\"", await Run("(.ToString (.Name (new System.Xml.Linq.XElement (System.Xml.Linq.XName:Get \"a\"))))"));
    }
}

public class ParinferTypedTests
{
    [Fact]
    public void NothingIsInferredWhileABlockCommentIsNotEnded() => Assert.False(
        Playground.PlaygroundSession.ParinferTyped(Parinfer.Mode.Smart, "(+ x 1 #)", "(+ x 1 #|)", 9, 8).Success);
}
