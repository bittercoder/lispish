using Lispish.EditorHelp;

namespace Lispish.Playground.Tests;

public class EditorHelpTests
{
    [Theory]
    [MemberData(nameof(EditorHelpRows.All), MemberType = typeof(EditorHelpRows))]
    public void The_playground_offers_them(int index, bool closed)
    {
        var (setup, code, cursor, has, lacks) = EditorHelpRows.Row(index, closed);
        var session = new PlaygroundSession(_ => { });

        var found = session.Complete(setup + code, setup.Length + cursor);

        foreach (var item in has) Assert.Contains(item, found.Items);
        foreach (var item in lacks) Assert.DoesNotContain(item, found.Items);
    }

    [Theory]
    [MemberData(nameof(EditorHelpRows.AllOrdered), MemberType = typeof(EditorHelpRows))]
    public void The_playground_puts_them_first(int index, bool closed)
    {
        var (setup, code, cursor, first) = EditorHelpRows.OrderedRow(index, closed);
        var session = new PlaygroundSession(_ => { });

        var found = session.Complete(setup + code, setup.Length + cursor);

        Assert.Equal(first.Order(), found.Items.Take(first.Length).Order());
    }

    [Theory]
    [InlineData("(defn f [(x :type (or String (List Integer)))] x)")]
    [InlineData("(defn f [(x :type (or String (List Integer")]
    public void Types_are_coloured_as_types(string source)
    {
        var types = Highlighting.Spans(source).Where(s => s.Class == "type").Select(s => source.Substring(s.Start, s.Length));

        Assert.Equal(["String", "Integer"], types);
    }

    [Theory]
    [InlineData("(get m :type other)")]
    [InlineData("(get m :type other")]
    public void A_keyword_that_is_only_called_type_colours_nothing(string source) =>
        Assert.DoesNotContain(Highlighting.Spans(source), s => s.Class == "type");
}
