using Lispish;

namespace Lispish.Tests;

/// <summary>Rows with fewer or more values than the header, and what :short-rows and :long-rows do with them.</summary>
[TestClass(DisableParallelization = true)]
public sealed class FrameRaggedTests : IDisposable
{
    private const string Require = "(require lispish.frames :as f)\n";
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-ragged").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + source).ToSyntax();
    }

    private static EvalException Error(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(Require + source));
    }

    private string File_(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return new StringValue(path).ToSyntax();
    }

    private const string Short = "\"a,b\\n1,2\\n3\\n4,5\"";
    private const string Long = "\"a,b\\n1,2\\n3,4,5\\n6,7\"";

    [Theory]
    [InlineData(Short, ":short-rows :fill", "#(1 3 4)", "#(2 nil 5)")]
    [InlineData(Short, ":short-rows :skip", "#(1 4)", "#(2 5)")]
    [InlineData(Long, ":long-rows :truncate", "#(1 3 6)", "#(2 4 7)")]
    [InlineData(Long, ":long-rows :skip", "#(1 6)", "#(2 7)")]
    public void RaggedRowsAreReadAsAsked(string csv, string option, string a, string b)
    {
        Assert.Equal(a, Eval($"(f/column (f/parse-csv {csv} {option}) :a)"));
        Assert.Equal(b, Eval($"(f/column (f/parse-csv {csv} {option}) :b)"));
        // As text of any separator.
        var tsv = csv.Replace(",", "\\t");
        Assert.Equal(b, Eval($"(f/column (f/parse-csv {tsv} :separator \"\\t\" {option}) :b)"));
    }

    [Theory]
    [InlineData("csv")]
    [InlineData("tsv")]
    public void EveryWayOfReadingAFileTakesThem(string extension)
    {
        var separator = extension == "tsv" ? "\t" : ",";
        var file = File_("r." + extension, "a,b\n1,2\n3\n4,5,6\n".Replace(",", separator));
        var options = ":short-rows :fill :long-rows :truncate";
        Assert.Equal("#(2 nil 5)", Eval($"(f/column (f/read {file} {options}) :b)"));
        Assert.Equal("#(2 nil 5)", Eval($"(f/column (f/collect (f/scan {file} {options})) :b)"));
        // The columns that are not wanted are passed over, and the rows are counted the same.
        Assert.Equal("#(2 nil 5)", Eval($"(f/column (f/collect (f/select (f/scan {file} {options}) :b)) :b)"));
        var out_ = File_("out.csv", "");
        Assert.Equal("3", Eval($"(f/sink (f/scan {file} {options}) {out_} :batch 1)"));
        Assert.Equal("#(2 nil 5)", Eval($"(f/column (f/read {out_}) :b)"));
        Assert.Equal("1", Eval($"(f/sink (f/scan {file} :short-rows :skip :long-rows :skip) {out_} :batch 1)"));
    }

    [Theory]
    [InlineData(":short-rows :truncate", "f/parse-csv: :short-rows is one of :error :fill :skip, but was given :truncate",
        "A short row has nothing to cut off.")]
    [InlineData(":long-rows :fill", "f/parse-csv: :long-rows is one of :error :truncate :skip, but was given :fill",
        "A long row has nothing to fill.")]
    [InlineData(":short-rows :fil", "f/parse-csv: :short-rows is one of :error :fill :skip, but was given :fil", "Did you mean :fill?")]
    [InlineData(":long-rows true", "f/parse-csv: :long-rows is one of :error :truncate :skip, but was given true",
        "Use :error, :truncate or :skip.")]
    public void AValueThatDoesNotSuitTheSideIsRefused(string option, string message, string hint)
    {
        var error = Error($"(f/parse-csv \"a\\n1\" {option})");
        Assert.Contains(message, error.Message);
        Assert.Contains(hint, DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData("(f/parse-csv \"a,b\\n1\")", ":short-rows", ":fill", ":skip")]
    [InlineData("(f/parse-csv \"a,b\\n1,2,3\")", ":long-rows", ":truncate", ":skip")]
    [InlineData("(f/parse-csv \"a,b\\n1\" :short-rows :error)", ":short-rows", ":fill", ":skip")]
    public void TheDefaultErrorOffersFixesThatRun(string source, string option, string first, string second)
    {
        var error = Error(source);
        var fixes = error.Diagnostic.Fixes;
        Assert.Equal(2, fixes.Count);
        Assert.All(fixes, f => Assert.Equal(Confidence.Suggestion, f.Confidence));
        foreach (var (fix, value) in fixes.Zip([first, second]))
        {
            var fixed_ = Fix.Apply(Require + source, fix.Edits);
            Assert.Contains($"{option} {value}", fixed_);
            using var evaluator = new Evaluator();
            Assert.StartsWith("#<frame", evaluator.EvalAll(fixed_).ToSyntax());
        }
    }

    [Fact]
    public void ANearValueIsFixed()
    {
        var source = "(f/parse-csv \"a\\n1\" :short-rows :fil)";
        var fix = Assert.Single(Error(source).Diagnostic.Fixes);
        Assert.Equal(Confidence.Likely, fix.Confidence);
        Assert.EndsWith(":short-rows :fill)", Fix.Apply(Require + source, fix.Edits));
    }

    [Fact]
    public void TheFixOfAScanIsMadeToTheScan()
    {
        var file = File_("s.csv", "a,b\n1\n");
        var source = $"(define p (f/scan {file}))\n(f/collect p)";
        var fix = Error(source).Diagnostic.Fixes[0];
        Assert.Contains($"(f/scan {file} :short-rows :fill))", Fix.Apply(Require + source, fix.Edits));
    }

    [Fact]
    public void ThroughApplyThereIsAHintAndNoFix()
    {
        var error = Error("(apply f/parse-csv (list \"a,b\\n1\"))");
        Assert.Empty(error.Diagnostic.Fixes);
        Assert.Contains(":short-rows :fill", DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData("(f/parse-markdown \"|a|\\n|-|\\n|1|\" :short-rows :fill)", "there is no option :short-rows")]
    [InlineData("(f/sink (f/columns :a #(1)) \"x.csv\" :long-rows :skip)", "f/sink: :long-rows is for reading a file")]
    public void OnlyWhatReadsSeparatedValuesTakesThem(string source, string message) =>
        Assert.Contains(message, Error(source).Message);
}
