using Lispish;

namespace Lispish.Tests;

/// <summary>:format as a media type, as a web request or response names what it carries.</summary>
public sealed class FrameMediaTypeTests : IDisposable
{
    private const string Require = "(require lispish.frames :as f)\n";
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-media").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string At(string file) => new StringValue(Path.Combine(_folder, file)).ToSyntax();

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + source).ToSyntax();
    }

    private static string Fails(string source) => Assert.Throws<EvalException>(() => Eval(source)).Message;

    [Theory]
    [InlineData("text/csv", "a\n1\n")]
    [InlineData("text/tab-separated-values", "a\n1\n")]
    [InlineData("text/markdown", "| a |\n| ---: |\n| 1 |\n")]
    [InlineData("text/html", "<table>\n<thead>\n<tr><th>a</th></tr>\n</thead>\n<tbody>\n<tr><td>1</td></tr>\n</tbody>\n</table>\n")]
    [InlineData("application/json", """[{"a":1}]""")]
    [InlineData("application/problem+json", """[{"a":1}]""")]
    [InlineData("application/vnd.fruit.v2+json; charset=utf-8", """[{"a":1}]""")]
    [InlineData("Text/CSV; Charset=\"UTF-8\"; header=present", "a\n1\n")]
    public void AMediaTypeSaysTheFormat(string type, string written)
    {
        var format = new StringValue(type).ToSyntax();
        Eval($"(f/write (f/columns :a #(1)) {At("fruit")} :format {format})");
        Assert.Equal(written, File.ReadAllText(Path.Combine(_folder, "fruit")));
        Assert.Equal("#(1)", Eval($"(f/column (f/read {At("fruit")} :format {format}) :a)"));
        Assert.Equal("#(1)", Eval($"(f/column (f/collect (f/scan {At("fruit")} :format {format})) :a)"));
    }

    [Theory]
    [InlineData("text/csv", "a\n1\n")]
    [InlineData("text/tab-separated-values", "a\n1\n")]
    public void SinkTakesAMediaType(string type, string written)
    {
        Eval($"(f/sink (f/columns :a #(1)) {At("out")} :format \"{type}\")");
        Assert.Equal(written, File.ReadAllText(Path.Combine(_folder, "out")));
    }

    [Fact]
    public void TheOptionsAreThoseOfTheFormatTheTypeNames()
    {
        Eval($"(f/write (f/columns :a #(1) :b #(2)) {At("x")} :format \"text/tab-separated-values\")");
        Assert.Equal("a\tb\n1\t2\n", File.ReadAllText(Path.Combine(_folder, "x")));
        Assert.Contains("there is no option :separator", Fails($"(f/read {At("x")} :format \"application/json\" :separator \",\")"));
    }

    [Theory]
    [InlineData("\"text/csv; charset=iso-8859-1\"", "f/read: files are read as UTF-8, but the media type says charset=iso-8859-1")]
    [InlineData("\"application/xml\"", "f/read: :format is one of :csv :tsv :markdown :html :json or a media type such as \"text/csv\", but was given \"application/xml\"")]
    [InlineData("\"csv\"", ", but was given \"csv\"")]
    [InlineData("\"\"", ", but was given \"\"")]
    public void WhatIsNotAFormatIsRefused(string format, string message) =>
        Assert.Contains(message, Fails($"(f/read {At("x")} :format {format})"));

    [Fact]
    public void WritingSaysWritten() => Assert.Contains("f/write: files are written as UTF-8",
        Fails($"(f/write (f/columns) {At("x")} :format \"text/csv; charset=utf-16\")"));

    [Fact]
    public void ANameThatDoesNotSayItsFormatSuggestsFormat()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(
            () => evaluator.EvalAll(Require + $"(f/write (f/columns :a #(1)) {At("fruit")})"));
        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains(":format :csv", shown);
        Assert.Contains(":format \"text/csv\"", shown);
    }
}
