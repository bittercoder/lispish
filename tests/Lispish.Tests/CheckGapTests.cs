using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What a strict check says of bounded numbers and of code that never runs.</summary>
public sealed class CheckGapTests
{
    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Severity <= 2)
    ];

    private const string Cups = "(cups :type (Integer :min 1))";

    [Theory]
    [InlineData($"(defn f [{Cups}] :returns Integer (* cups 3))")]
    [InlineData($"(defn f [{Cups}] :returns Integer (- cups 1))")]
    [InlineData($"(defn f [{Cups}] :returns Integer (+ cups (inc cups)))")]
    [InlineData($"(defn f [{Cups}] :returns Integer (apply + [cups cups]))")]
    public void Arithmetic_on_a_bounded_integer_gives_an_integer(string source) => Assert.Empty(Found(source));

    [Fact]
    public void A_bounded_integer_used_as_a_string_is_still_reported() =>
        Assert.Single(Found($"(defn f [{Cups}] :returns String (* cups 3))"));

    [Theory]
    [InlineData("(defn f [] :returns Integer (def y nil) (unless (nil? y) (+ y 1)) 1)")]
    [InlineData("(defn f [(x :type Integer?)] :returns Integer (if (nil? x) (if (some? x) (+ x 1) 2) x))")]
    [InlineData("(defn f [x] :returns Integer (if (nil? x) (if (some? x) (+ x 1) 2) 3))")]
    public void A_use_that_never_runs_is_not_reported(string source) => Assert.Empty(Found(source));

    [Fact]
    public void A_use_of_nil_that_does_run_is_still_reported() =>
        Assert.Single(Found("(defn f [(x :type Integer?)] :returns Integer (if (nil? x) (+ x 1) x))"));

    private const string Shapes =
        "(module shapes (export Shape Circle Square))\n(defunion Shape (Circle r) (Square s))\n";

    private static string Checked(params (string Name, string Source)[] files)
    {
        using var folder = new ScriptFolder();
        foreach (var (name, source) in files) folder.Write(name, source);
        var output = new StringWriter();
        var errors = new StringWriter();
        Check.Run(Path.Combine(folder.Path, files[0].Name), output, errors);
        return folder.Said(errors);
    }

    [Fact]
    public void A_pattern_of_a_whole_union_needs_no_test_in_scope() => Assert.DoesNotContain("Case read as a type",
        Checked(("main.lsp", "(require \"shapes.lsp\" :refer (Shape))\n(match 5 (Shape s) s _ 0)"), ("shapes.lsp", Shapes)));

    [Fact]
    public void A_pattern_of_a_case_without_its_test_is_still_reported() => Assert.Contains("Case read as a type",
        Checked(("main.lsp", "(require \"shapes.lsp\" :refer (Circle))\n(match 5 (Circle s) s _ 0)"), ("shapes.lsp", Shapes)));

    [Fact]
    public void A_loaded_file_can_use_what_its_loader_defines_and_requires() => Assert.DoesNotContain("is not defined",
        Checked(
            ("main.lsp", "(require \"u.lsp\" :refer (helper))\n(def limit 3)\n(load \"other.lsp\")\n(show)"),
            ("u.lsp", "(module u (export helper))\n(defn helper [] 1)"),
            ("other.lsp", "(defn show [] :returns nil (println limit (helper) (show)))\n(println limit)")));

    [Fact]
    public void A_name_that_no_loader_has_is_still_reported() => Assert.Contains("'nowhere' is not defined",
        Checked(("main.lsp", "(def limit 3)\n(load \"other.lsp\")"), ("other.lsp", "(println nowhere limit)")));

    [Fact]
    public void A_modules_private_name_is_not_within_reach_of_what_it_loads() => Assert.Contains("'secret' is not defined",
        Checked(("m.lsp", "(module m (export))\n(defn secret [] 1)\n(load \"inner.lsp\")"), ("inner.lsp", "(println (secret))")));
}
