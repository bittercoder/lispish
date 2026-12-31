using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check says of a field name that <c>with</c> is given.</summary>
public sealed class WithFieldTests
{
    private const string Book = "(defrecord Book [title pages])\n";

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Code == "unknown-field")
    ];

    [Theory]
    [InlineData(Book + "(with (Book \"a\" 1) :titel \"b\")")]
    [InlineData(Book + "(defn f [(b :type Book)] (with b :pages 2 :titel \"b\"))")]
    [InlineData("(defunion Item (Book title pages) (Film title))\n(with (Book \"a\" 1) :titel \"b\")")]
    public void A_field_the_record_does_not_have_is_found_before_running(string source)
    {
        var found = Assert.Single(Found(source));
        Assert.Equal("a Book has no :titel", found.Message);
        Assert.Equal(":title", Assert.Single(Assert.Single(found.Fixes).Edits).Text);
    }

    [Theory]
    [InlineData(Book + "(with (Book \"a\" 1) :title \"b\" :pages 2)")]
    [InlineData(Book + "(defn f [b] (with b :titel \"b\"))")]
    [InlineData(Book + "(defn Book [a b] {})\n(with (Book \"a\" 1) :titel \"b\")")]
    [InlineData(Book + "(defn f [with] (with (Book \"a\" 1) :titel \"b\"))")]
    public void Nothing_is_said_where_the_record_cannot_be_told(string source) => Assert.Empty(Found(source));
}
