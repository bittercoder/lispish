namespace Lispish.Playground.Tests;

/// <summary>What is kept between an editor's questions is never given for a text or a session that has since changed.</summary>
public class EditorCacheTests
{
    private const string Text = "(defn width [] (* unit 2))\n(width ";

    private static string? Returns(PlaygroundSession session, string text) =>
        session.Signatures(text, text.Length)[0].Result;

    [Fact]
    public void The_result_of_a_function_follows_the_text()
    {
        var session = new PlaygroundSession(_ => { });

        Assert.Equal("Returns Integer.", Returns(session, "(def unit 1)\n" + Text));
        Assert.Equal("Returns Integer.", Returns(session, "(def unit 1)\n" + Text));
        Assert.Equal("Returns Number.", Returns(session, "(def unit 1.5)\n" + Text));
        Assert.Equal("Returns Integer.", Returns(session, "(def unit 1)\n" + Text));
    }

    [Fact]
    public async Task The_result_of_a_function_follows_what_the_session_has_run()
    {
        var session = new PlaygroundSession(_ => { });
        var before = Returns(session, Text);

        await session.RunAsync("(def unit 1)");
        var integer = Returns(session, Text);
        await session.RunAsync("(def unit 1.5)");

        Assert.NotEqual(integer, before);
        Assert.NotEqual(integer, Returns(session, Text));
    }

    [Fact]
    public void Problems_and_hovers_follow_the_text()
    {
        var checker = new PlaygroundChecker();
        const string wrong = "(def unit 1)\n(+ unit missing)", right = "(def unit 1)\n(+ unit 2)";

        Assert.Single(checker.Check(wrong));
        Assert.Empty(checker.Check(new string(right.ToCharArray())));
        Assert.Single(checker.Check(new string(wrong.ToCharArray())));
        Assert.Contains("1.5", checker.Hover("(def unit 1.5)\nunit", 16)!.Markdown);
        Assert.DoesNotContain("1.5", checker.Hover("(def unit 1)\nunit", 14)!.Markdown);
    }

    [Fact]
    public void Each_part_of_a_name_keeps_what_is_said_of_it()
    {
        const string text = "(require lispish.stm :as s)\n(s:tref 1)";
        var member = text.IndexOf("tref", StringComparison.Ordinal);
        var alias = member - 2;
        var asked = new PlaygroundChecker();

        asked.Hover(text, member);

        Assert.Equal(new PlaygroundChecker().Hover(text, alias), asked.Hover(text, alias));
    }
}
