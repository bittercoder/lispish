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
}
