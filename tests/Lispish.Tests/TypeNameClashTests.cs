using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What is said of names that types share, and of C#'s names for types.</summary>
public sealed class TypeNameClashTests
{
    private const string Timers = "(import System.Timers.Timer)\n(import System.Threading.Timer)";

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code is "shadowed-type" or "clashing-import" or "type-spelling")
    ];

    [Theory]
    [InlineData("(defrecord List [a])")]
    [InlineData("(defenum Guid :a :b)")]
    [InlineData("(deftype Number Int32)")]
    [InlineData("(import System.Collections.Generic.List<>)\n(defn f [(x :type List)] x)")]
    [InlineData("(import System.Text.StringBuilder :as List)")]
    public void A_name_that_hides_a_built_in_type_is_warned_of(string source)
    {
        var found = Assert.Single(Found(source));
        Assert.Equal("shadowed-type", found.Code);
        Assert.Contains("lispish/", found.Message);
    }

    [Theory]
    [InlineData("(import System.Guid)")]
    [InlineData("(import System.Collections.Generic.List<>)\n(new List<int>)")]
    [InlineData("(import System.Text.StringBuilder)")]
    [InlineData("(defrecord Order [a])")]
    [InlineData("(import System.Timers.Timer)\n(import System.Timers.Timer)")]
    [InlineData("(import System.Threading.Tasks.Task)\n(import System.Threading.Tasks.Task<>)")]
    [InlineData("(import System.Timers.Timer)\n(import System.Threading.Timer :as Ticker)")]
    public void Other_names_are_not(string source) => Assert.Empty(Found(source));

    [Fact]
    public void Two_imports_of_one_name_are_an_error_with_a_fix()
    {
        var found = Assert.Single(Found(Timers));
        Assert.Equal("clashing-import", found.Code);
        var edit = Assert.Single(Assert.Single(found.Fixes).Edits);
        Assert.Equal(
            "(import System.Timers.Timer)\n(import System.Threading.Timer :as ThreadingTimer)",
            Timers.Remove(edit.Start, edit.End - edit.Start).Insert(edit.Start, edit.Text));
        using var evaluator = new Evaluator();
        var ran = Assert.Throws<EvalException>(() => evaluator.EvalAll(Timers));
        Assert.Equal(found.Message, ran.Diagnostic.Primary?.Text);
        Assert.StartsWith("import: Timer is already the name of System.Timers.Timer", ran.Message);
    }

    [Theory]
    [InlineData("(defn f [(x :type int)] x)", "Int32")]
    [InlineData("(defn f [(x :type (List string))] x)", "String")]
    [InlineData("(defn f [x] :returns bool x)", "Boolean")]
    [InlineData("(defrecord R [(a :type long)])", "Int64")]
    public void CSharps_names_have_a_fix_to_the_types(string source, string name)
    {
        var found = Assert.Single(Found(source));
        Assert.Equal("type-spelling", found.Code);
        Assert.Equal(name, Assert.Single(Assert.Single(found.Fixes).Edits).Text);
    }
}
