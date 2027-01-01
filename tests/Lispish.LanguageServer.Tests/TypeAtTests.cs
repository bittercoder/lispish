using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

// A question reads only what it needs of a file, so these ask about what is typed by something written elsewhere.
public class TypeAtTests
{
    [Theory]
    [InlineData("""
        (defn later [] (earlier))
        (defn earlier [] "a")
        (do (later))
        """, "(later)", "String")]
    [InlineData("""
        (def held (atom "a"))
        (defn store [(s :type String)] (reset! held s))
        (do (deref held))
        """, "(deref held))", "String")]
    [InlineData("""
        (defn other [(x :type Int32)] x)
        (defn asked [(x :type String)] (do x))
        """, "x))", "String")]
    public void What_another_definition_says_is_still_read(string text, string at, string type)
    {
        var found = new Checker(() => new Evaluator()).TypeAt(text, text.LastIndexOf(at, StringComparison.Ordinal));

        Assert.Equal(type, found?.Type.ToString());
    }

    [Fact]
    public void A_cell_that_many_functions_write_is_asked_about()
    {
        var text = "(def held (atom \"a\"))\n"
            + string.Concat(Enumerable.Range(0, 2000).Select(i => $"(defn f{i} [] (reset! held \"b\"))\n"))
            + "(do (deref held))";

        var found = new Checker(() => new Evaluator()).TypeAt(text, text.LastIndexOf("(deref", StringComparison.Ordinal));

        Assert.Equal("String", found?.Type.ToString());
    }
}
