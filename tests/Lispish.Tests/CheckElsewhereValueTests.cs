using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What a strict check knows of a name that another file, or more than one definition, gives a value.</summary>
public sealed class CheckElsewhereValueTests
{
    private static string Checked(params (string Name, string Source)[] files)
    {
        using var folder = new ScriptFolder();
        foreach (var (name, source) in files) folder.Write(name, source);
        var output = new StringWriter();
        var errors = new StringWriter();
        Check.Run(Path.Combine(folder.Path, files[0].Name), output, errors);
        return folder.Said(errors);
    }

    private const string Module = "(module m (export limit name))\n(def limit 3)\n(def (name :type String) (str \"a\"))\n";

    private static string Used(string body) =>
        Checked(("main.lsp", "(require \"m.lsp\" :refer (limit name))\n" + body), ("m.lsp", Module));

    [Theory]
    [InlineData("(defn f [] :returns String limit)\n(f)")]
    [InlineData("(inc name)")]
    public void A_value_of_another_file_has_a_type(string body) => Assert.Contains("Wrong type", Used(body));

    [Fact]
    public void A_value_of_another_file_used_as_its_type_is_not_reported() =>
        Assert.DoesNotContain("error", Used("(defn f [] :returns Integer (+ limit 1))\n(f)"));

    [Fact]
    public void A_value_that_set_changes_elsewhere_is_not_given_a_type() => Assert.DoesNotContain("error", Checked(
        ("main.lsp", "(load \"part.lsp\")\n(defn f [] :returns Integer (.Length n))\n(f)\n"),
        ("part.lsp", "(def n 0)\n(set!\n n \"a\")\n")));

    private const string Made =
        "(module m (export text builder point untyped later))\n"
        + "(defrecord Point [(x :type Integer)])\n"
        + "(defn mk [] :returns String \"a\")\n"
        + "(defn-async mka [] :returns String \"a\")\n"
        + "(defn raw [] \"a\")\n"
        + "(def text (mk))\n"
        + "(def builder (new System.Text.StringBuilder \"a\"))\n"
        + "(def point (Point 1))\n"
        + "(def untyped (raw))\n"
        + "(def later (mka))\n";

    private static string UsedMade(string body) => Checked(
        ("main.lsp", "(require \"m.lsp\" :refer (text builder point untyped later))\n" + body), ("m.lsp", Made));

    [Theory]
    [InlineData("(inc text)")]
    [InlineData("(inc builder)")]
    [InlineData("(inc point)")]
    public void A_value_of_another_file_made_by_a_call_or_constructor_has_a_type(string body) =>
        Assert.Contains("Wrong type", UsedMade(body));

    [Theory]
    [InlineData("(defn f [] :returns Integer (.Length text))\n(f)")]
    [InlineData("(.Append builder \"b\")")]
    [InlineData("(defn f [] :returns Integer (:x point))\n(f)")]
    [InlineData("(inc untyped)")]
    public void Such_a_value_used_as_what_it_is_is_not_reported(string body) =>
        Assert.DoesNotContain("error", UsedMade(body));

    [Fact]
    public void A_value_from_a_function_that_set_replaces_is_not_given_a_type() => Assert.DoesNotContain("error", Checked(
        ("main.lsp", "(require \"m.lsp\" :refer (n))\n(inc n)\n"),
        ("m.lsp", "(module m (export n))\n(defn mk [] :returns String \"a\")\n(set! mk (fn [] 1))\n(def n (mk))\n")));

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(def n \"a\")\n(def n \"b\")\n(inc n)")]
    [InlineData("(defn f [] :returns String \"a\")\n(defn f [] :returns String \"b\")\n(inc (f))")]
    public void A_name_defined_twice_alike_has_that_type(string source) =>
        Assert.Equal("wrong-type", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(def n \"a\")\n(def n 1)\n(inc n)")]
    [InlineData("(def n \"a\")\n(def n \"b\")\n(set! n 1)\n(inc n)")]
    public void A_name_defined_twice_with_types_that_differ_is_not_given_one(string source) =>
        Assert.DoesNotContain(Found(source), f => f.Code == "wrong-type");
}
