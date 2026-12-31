using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary><c>:meta</c> on a module, and <c>doc</c> written through it on values and async functions.</summary>
public sealed class MetaOnMoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Required(string module, string code)
    {
        var path = Path.Combine(_folder, "shop.lsp");
        File.WriteAllText(path, module);
        using var evaluator = new Evaluator();
        evaluator.EvalAll($"(require \"{path.Replace('\\', '/')}\")");
        return evaluator.EvalAll(code).ToSyntax();
    }

    [Theory]
    [InlineData("(meta-of shop since)", "{:version \"1.0\"}")]
    [InlineData("(meta shop)", "{:since {:version \"1.0\"}}")]
    public void A_module_takes_metadata(string code, string expected) =>
        Assert.Equal(expected, Required("(module shop (:meta (since \"1.0\")) (export x))\n(def x 1)", code));

    [Fact]
    public void A_key_that_a_module_cannot_take_is_refused() =>
        Assert.Contains("cannot go on a module",
            Assert.ThrowsAny<EvalException>(() => Required("(module shop (:meta (private)) (export))", "1")).Message);

    [Theory]
    [InlineData("(def x (:meta (doc \"The limit\")) 1)", "x")]
    [InlineData("(defn-async x (:meta (doc \"The limit\")) [] 1)", "x")]
    [InlineData("(def x (:meta (doc \"The limit\")) (fn [] 1))", "x")]
    public void Doc_reads_what_meta_says(string definition, string name)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(definition);
        Assert.Contains("The limit", evaluator.EvalAll($"(doc-string '{name})").ToSyntax());
    }

    [Theory]
    [InlineData("(def x (:meta (doc \"The limit\")) 1)\nx|")]
    [InlineData("(defn-async x (:meta (doc \"The limit\")) [] 1)\n(x|")]
    public void Hover_reads_it_too(string source)
    {
        var (_, findings) = (source, Server.ForCheck(() => new Evaluator()).CheckText("file:///m.lsp", source.Replace("|", "")));
        Assert.DoesNotContain(findings, f => f.Code == "metadata");
        var form = (List)Parser.ParseAll(source.Split('\n')[0])[0];
        Assert.Equal("The limit", TextDefinition.Doc(form));
    }
}
