namespace Lispish.Tests;

/// <summary>Completion of the columns of a frame, in a file and at a REPL.</summary>
public class FrameColumnHelpTests
{
    private const string Sales = "(require lispish.frames :as f) (def sales (f/columns :fruit [\"a\"] :units [1] :price [1M])) ";

    private static (IReadOnlyList<string> Items, IReadOnlyList<string?>? Details) Complete(string marked, string? session = null)
    {
        using var evaluator = new Evaluator();
        if (session is not null) evaluator.EvalAll(session);
        var cursor = marked.IndexOf('|');
        var found = new Completer(evaluator).Complete(marked.Remove(cursor, 1), cursor);
        return (found.Items, found.Details);
    }

    [Theory]
    [InlineData(Sales + "(f/select sales :|", ":fruit :units :price")]
    [InlineData(Sales + "(f/select sales :|)", ":fruit :units :price")]
    [InlineData(Sales + "(f/select sales :fruit :|)", ":units :price")]
    [InlineData(Sales + "(f/select sales :p|", ":price")]
    [InlineData(Sales + "(f/where sales (> :|", ":fruit :units :price")]
    [InlineData(Sales + "(f/where sales (> :|))", ":fruit :units :price")]
    [InlineData(Sales + "(f/with sales :total (* :units :|", ":fruit :units :price")]
    [InlineData(Sales + "(f/drop (f/select sales :fruit :units) :|", ":fruit :units")]
    [InlineData(Sales + "(-> sales (f/rename :units :qty) (f/where (> :|", ":fruit :qty :price")]
    [InlineData(Sales + "(-> sales (f/group-by :fruit) (f/agg :n (count)) (f/sort-by :|", ":fruit :n")]
    [InlineData(Sales + "(f/join sales sales :on :|", ":fruit :units :price")]
    public void Columns_are_offered_after_the_verbs(string text, string columns) =>
        Assert.Equal(columns.Split(' '), Complete(text).Items);

    [Fact]
    public void Each_column_says_its_type() =>
        Assert.Equal(["String", "Int64", "Decimal"], Complete(Sales + "(f/select sales :|").Details!);

    [Theory]
    [InlineData("(f/select sales :|")]
    [InlineData("(f/where sales (> :|")]
    public void A_frame_of_the_session_has_its_columns_offered(string text) =>
        Assert.Equal([":fruit", ":units", ":price"], Complete(text, Sales).Items);

    [Fact]
    public void A_column_is_not_offered_where_a_new_name_is() =>
        Assert.DoesNotContain("String", Complete(Sales + "(f/with sales :|").Details ?? []);
}
