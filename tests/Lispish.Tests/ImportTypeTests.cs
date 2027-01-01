using Lispish;

namespace Lispish.Tests;

/// <summary>(import Namespace.Type) lets the type be written by its own name.</summary>
[LooseByDefault]
public class ImportTypeTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(import System.Collections.Generic.List<>)\n(.Count (new List<int> (list 1 2)))", "2")]
    [InlineData("(import System.Collections.Generic.List)\n(.Count (new List<int>))", "0")]
    [InlineData("(import System.Collections.Generic.Dictionary<,>)\n(.Count (new Dictionary<string,int>))", "0")]
    [InlineData("(import System.Text.StringBuilder)\n(str (new StringBuilder \"ab\"))", "\"ab\"")]
    [InlineData("(import System.Math)\n(Math:Max 3 7)", "7")]
    [InlineData("(import System.Linq)\n(.Count (list 1 2))", "2")]
    public void A_type_is_imported_by_its_full_name(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(import System.Collections.Generic.List<int>)", ":as")]
    [InlineData("(import System.Math<>)", "Unknown .NET type")]
    [InlineData("(import System.Nothing.Here)", "Unknown .NET namespace or type")]
    public void Mistakes_are_reported(string source, string expected) =>
        Assert.Contains(expected, Assert.Throws<EvalException>(() => Eval(source)).Message);

    [Fact]
    public void Check_knows_the_name_the_import_gives()
    {
        using var folder = new ScriptFolder();
        folder.Write("app.lsp", "(import System.Collections.Generic.Queue<>)\n(defn f [] (new Queue<int>))\n(import System.Math)\n(Math:Max 1 2)");
        var errors = new StringWriter();

        var code = Check.Run(Path.Combine(folder.Path, "app.lsp"), new StringWriter(), errors);

        Assert.True(code == 0, folder.Said(errors));
    }

    [Fact]
    public void Completion_offers_the_members_of_the_imported_type()
    {
        using var evaluator = new Evaluator();
        const string source = "(import System.Math)\n(Math:Ma";

        var found = new Completer(evaluator).Complete(source, source.Length);

        Assert.Contains("Max", found.Items);
    }
}
