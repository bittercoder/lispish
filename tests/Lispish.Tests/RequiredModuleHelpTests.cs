using Lispish;

namespace Lispish.Tests;

public class RequiredModuleHelpTests
{
    private const string AsF = "(require lispish.frames :as f)\n";

    private static (string Text, int Cursor) At(string source)
    {
        var cursor = source.IndexOf('|');
        return cursor < 0 ? (source, source.Length) : (source.Remove(cursor, 1), cursor);
    }

    private static Completions Complete(string source)
    {
        using var evaluator = new Evaluator();
        var (text, cursor) = At(source);
        return new Completer(evaluator).Complete(text, cursor);
    }

    private static SignatureLine? Signature(string source)
    {
        using var evaluator = new Evaluator();
        var (text, cursor) = At(source);
        return new SignatureHelper(evaluator).At(text, cursor);
    }

    [Fact]
    public void WhatAnAliasExportsIsOfferedBeforeTheRequireHasRun()
    {
        var found = Complete(AsF + "(f/ba|)");

        Assert.Equal(["f/bar", "f/batch"], found.Items);
        Assert.Equal("function", found.Kind(0));
        Assert.Equal(AsF.Length + 1, found.Start);
        Assert.StartsWith("(f/bar frame &key x y series title width height theme) - A bar chart", found.Detail(0));
    }

    [Theory]
    [InlineData("(f/bar |stock)", "(f/bar frame [:x x] [:y y] [:series series] [:title title] [:width width] [:height height] [:theme theme])", 0)]
    [InlineData("(f/bar stock :x |:fruit)", "(f/bar frame [:x x] [:y y] [:series series] [:title title] [:width width] [:height height] [:theme theme])", 1)]
    [InlineData("(f/columns |)", "(f/columns & names-and-values)", 0)]
    public void ACallThroughAnAliasShowsItsSignature(string call, string label, int active)
    {
        var line = Signature(AsF + call)!;

        Assert.Equal(label, line.Label);
        Assert.Equal(active, line.Active);
    }

    [Fact]
    public void AReferredNameIsOfferedAndShowsItsSignature()
    {
        const string refer = "(require lispish.frames :refer (histogram) :rename ((histogram hist)))\n";

        Assert.Contains("hist", Complete(refer + "(his|)").Items);
        Assert.Equal("(hist frame column [:bins bins] [:title title] [:width width] [:height height] [:theme theme])", Signature(refer + "(hist |)")!.Label);
    }

    [Theory]
    [InlineData("(require lispish.frames)\n(histo|)")]
    [InlineData("(do (require lispish.frames :refer (histogram)))\n(histo|)")]
    public void EveryWayOfRequiringIsFollowed(string source) => Assert.Contains("histogram", Complete(source).Items);

    [Fact]
    public void TheDocCardOfAnExportIsItsDocstring()
    {
        using var evaluator = new Evaluator();

        var help = new Completer(evaluator).Help("f/line", AsF)!;

        Assert.Equal("(f/line frame &key x y series title width height theme)", help.Signature);
        Assert.Equal("function", help.Kind);
        Assert.StartsWith("A line chart", help.Doc);
    }

    [Fact]
    public void AMacroThatIsExportedIsSaidToBeOne() =>
        Assert.Equal("macro", Complete("(require lispish.testing :as t)\n(t/defte|)").Kind(0));

    [Theory]
    [InlineData("(require lispish.nothing :as f)\n(f/|)")]
    [InlineData("(require \"missing.lsp\" :as f)\n(f/|)")]
    [InlineData("(require :as f)\n(f/|)")]
    [InlineData("(require lispish.frames :as f\n(f/|")]
    public void ARequireThatLeadsNowhereOffersNothing(string source) => Assert.Empty(Complete(source).Items);
}
