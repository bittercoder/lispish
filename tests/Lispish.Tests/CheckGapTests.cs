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

    private const string Ints = "(def ints (new System.Collections.Generic.List<int>))\n";
    private const string Ages = "(def ages (new System.Collections.Generic.Dictionary<string,int>))\n";
    private const string Shared = "(def shared (new System.Collections.Concurrent.ConcurrentDictionary<string,int>))\n";

    [Theory]
    [InlineData(Ints + "(.Add ints \"a\")")]
    [InlineData(Ints + "(.Insert ints 0 \"a\")")]
    [InlineData(Ints + "(.Item ints \"a\")")]
    [InlineData(Ints + "(set! (.Item ints 0) \"a\")")]
    [InlineData(Ints + "(-> ints (.Add \"a\"))")]
    [InlineData(Ages + "(-> ages (.Add \"a\" \"x\"))")]
    [InlineData(Ages + "(get ages 1)")]
    [InlineData("(def ages (mutable-dict (String Integer)))\n(get ages :a)")]
    [InlineData(Shared + "(.TryRemove shared 1)")]
    public void A_wrong_item_or_key_is_reported(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData(Ints + "(.Add ints 1)\n(.Insert ints 0 2)\n(.Item ints 0)\n(set! (.Item ints 0) 3)\n(-> ints (.Add 4))")]
    [InlineData(Ages + "(-> ages (.Add \"a\" 1))\n(get ages \"a\")\n(get ages nil)\n(get ages \"b\" 0)")]
    [InlineData(Shared + "(.TryRemove shared \"a\")")]
    [InlineData("(def labels (new System.Collections.Generic.List<string>))\n(.Add labels nil)")]
    public void A_right_item_or_key_is_not_reported(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData(Ages + "(defn f [(k :type String?)] :returns Any (get ages k 0))")]
    [InlineData(Shared + "(.TryRemove shared (new System.Collections.Generic.KeyValuePair<string,int> \"a\" 1))")]
    public void A_nil_key_of_get_and_a_pair_to_remove_are_not_reported(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(has? ages 1)")]
    public void The_error_of_a_wrong_key_names_has_when_run(string call)
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(Ages + call));
        Assert.DoesNotContain("ContainsKey", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void The_error_of_a_wrong_key_names_get_when_run()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(Ages + "(get ages 1)"));
        Assert.DoesNotContain("ContainsKey", DiagnosticRenderer.Render(error));
    }
}
