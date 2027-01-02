namespace Lispish.Tests;

/// <summary><c>lispish doc</c>.</summary>
public sealed class DocumentationCommandTests
{
    private static (int Code, string Output) Doc(bool search, params string[] words)
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Documentation.Run(words, search, output, errors);
        return (code, output.ToString());
    }

    [Fact]
    public void A_name_is_described()
    {
        var (code, output) = Doc(false, "swap!");

        Assert.Equal(0, code);
        Assert.StartsWith("swap!  (function)\n\n(swap! ", output);
        Assert.Contains("Guide: lispish doc ", Doc(false, "defconstraint").Output);
    }

    [Theory]
    [InlineData("errors.md")]
    [InlineData("getting-started")]
    public void A_page_is_printed(string page)
    {
        var (code, output) = Doc(false, page);

        Assert.Equal(0, code);
        Assert.StartsWith("# ", output);
        Assert.DoesNotContain("{{", output);
    }

    [Fact]
    public void A_search_finds_names_and_pages()
    {
        var output = Doc(true, "supervisor").Output;

        Assert.Contains("Names (more with: lispish doc <name>)\n", output);
        Assert.Contains("supervisors.md", output);
        Assert.Equal("Nothing mentions qqzzy. Try fewer or other words.\n", Doc(true, "qqzzy").Output);
    }

    [Fact]
    public void With_nothing_asked_the_pages_are_listed() =>
        Assert.Contains("errors.md", Doc(false).Output);

    [Fact]
    public void A_check_can_write_json()
    {
        using var folder = new ScriptFolder();
        var file = Path.Combine(folder.Path, "a.lsp");
        File.WriteAllText(file, "(nothing-of-the-kind 1)\n");
        var errors = new StringWriter();

        Assert.Equal(1, Check.Run(file, new StringWriter(), errors, json: true));

        Assert.StartsWith("{\"severity\":\"warning\",\"source\":\"check\",", errors.ToString());
        Assert.Equal(
            new Command.Check("a.lsp", Json: true),
            CommandLine.Read(Tool.Lispish, ["--errors=json", "check", "a.lsp"], folder.Path));
    }
}
