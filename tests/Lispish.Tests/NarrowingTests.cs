using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>Where (matches? type name) has held, the name is known to be of the type.</summary>
public sealed class NarrowingTests
{
    private const string Count = "(defn count-of [(n :type Integer)] n) ";

    private static string Check(string form) => string.Join('\n',
        Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Count + "\n" + form)
            .Where(f => f.Code == "wrong-type").Select(f => f.Whole!.Primary!.Text));

    [Theory]
    [InlineData("(fn [x] (when (matches? String x) (count-of x)))")]
    [InlineData("(fn [x] (if (matches? String x) (count-of x) 0))")]
    [InlineData("(fn [x] (and (matches? String x) (count-of x)))")]
    [InlineData("(fn [x y] (when (and y (matches? String x)) (count-of x)))")]
    public void The_name_has_the_type_where_the_test_held(string form) => Assert.Equal(
        "matches? has found this to be String", Check(form));

    [Theory]
    [InlineData("(fn [x] (if (matches? String x) 0 (count-of x)))")]
    [InlineData("(fn [x] (do (matches? String x) (count-of x)))")]
    [InlineData("(fn [x] (when (matches? String x) (let [x 1] (count-of x))))")]
    [InlineData("(fn [x] (when (matches? Integer x) (count-of x)))")]
    [InlineData("(fn [x] (when (matches? String x) (set! x 1) (count-of x)))")]
    public void The_name_has_no_type_elsewhere(string form) => Assert.Equal("", Check(form));

    [Fact]
    public void Another_name_by_the_same_spelling_is_not_narrowed()
    {
        const string source = "(fn [x] (when (matches? System.Uri x) (let [x \"abc\"] (x.))))";
        using var evaluator = new Evaluator();

        var found = new Completer(evaluator).Complete(source, source.IndexOf("x.)", StringComparison.Ordinal) + 2);

        Assert.DoesNotContain(found.Items, i => i.EndsWith("Host", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("(fn [x] (when (matches? System.Uri x) (x.Ho|")]
    [InlineData("(fn [x] (cond (matches? System.Uri x) (x.Ho|)))")]
    [InlineData("(fn [x] (when (matches? System.Uri x) (x.Ho|)))")]
    [InlineData("(fn [x] (if (matches? (or System.Uri nil) x) (x.Ho|) 0))")]
    public void Members_of_the_type_are_completed_where_the_test_held(string source)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');

        var found = new Completer(evaluator).Complete(source.Remove(cursor, 1), cursor);

        Assert.Contains(found.Items, i => i.EndsWith("Host", StringComparison.Ordinal));
    }
}
