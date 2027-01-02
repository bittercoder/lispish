using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode asks of a file or a project, which nothing else does.</summary>
public sealed class StrictModeTests
{
    private const string Colour = "(defenum Colour :red :green :blue)\n";

    private const string Shape = "(defunion Shape (Circle r) (Square s))\n";

    private static List<Finding> Found(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Code is "strict" or "incomplete-match")];

    private static List<Finding> Errors(string source) => [.. Found("(language :types :strict)\n" + source).Where(f => f.Severity == 1)];

    private static string Fixed(string source, Finding finding)
    {
        var text = "(language :types :strict)\n" + source;
        foreach (var (start, end, with) in finding.Fixes[0].Edits.OrderByDescending(e => e.Start))
            text = text[..start] + with + text[end..];
        return text["(language :types :strict)\n".Length..];
    }

    [Fact]
    public void A_file_with_no_setting_is_strict() => Assert.NotEmpty(Found("(defn id [x] x)"));

    [Theory]
    [InlineData("(defmacro f [xs]\n  (declare (shape (:expr xs (List Integer))))\n  `(inc (first ~xs)))")]
    [InlineData("(defn f [] :returns Integer (let [a 1] (set! a \"x\") 2))\n(foo")]
    public void Strict_asks_nothing_of_code_that_nobody_finished_or_wrote(string source) =>
        Assert.DoesNotContain(Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source),
            f => f.Code is "shape-contradicts" or "wrong-type");

    // The types added for strict mode are checked when these run.
    [Theory]
    [InlineData("(sort-by inc nil)")]
    [InlineData("(sort-by inc > nil)")]
    public void A_typed_library_still_takes_nil(string source)
    {
        using var evaluator = new Evaluator();
        Assert.Equal("()", evaluator.EvalAll(source).ToSyntax());
    }

    [Theory]
    [InlineData("(defn f [x] (check-arg x (number? x) \"a number\") (inc x))")]
    [InlineData("(defn f [x] (check-arg x (matches? Number x) \"a number\") (let [] (inc x)))")]
    [InlineData("(defn f [x] (check-on-error x (number? x) \"a number\" (+ x 1)))")]
    [InlineData("(defn f [x] :returns Any (if (list? x) (first x) x))")]
    [InlineData("(defn f [] (close! (promise-chan)))")]
    [InlineData("(defmacro f [x] (if (and (list? x) (not (empty? x))) (first x) x))")]
    [InlineData("(defn f [x] :returns Any (check-arg x (or (pid? x) (keyword? x)) \"a pid\") (send x 1))")]
    [InlineData("(defn f [x] :returns Boolean (if (chan? x) (close! x) false))")]
    [InlineData("(defn f [x] :returns Boolean (if (hash-map? x) (empty? (keys x)) false))")]
    [InlineData("(defn f [x] :returns Boolean (not (and (number? x) (neg? x))))")]
    [InlineData("(defn f [x] :returns Boolean (not (or (nil? x) (pid? x))))")]
    [InlineData("(defn f [x] :returns Boolean (not (or (nil? x) (raise-error \"x\"))))")]
    public void A_checked_argument_has_the_type_that_was_asked_of_it(string source) =>
        Assert.Empty(Errors(source));

    [Theory]
    [InlineData("(defn f [x] :returns Number (inc x) (check-arg x (number? x) \"a number\") 1)")]
    [InlineData("(defn f [x] :returns Number (check-on-error x (number? x) \"a number\" 1) (inc x))")]
    [InlineData("(defn f [x (c :type Boolean)] :returns Number (if c (check-arg x (number? x) \"a number\") (inc x)) 1)")]
    [InlineData("(defn f [x (c :type Boolean)] :returns Number (cond c (check-arg x (number? x) \"a number\") :else (inc x)) 1)")]
    [InlineData("(defn f [x (c :type Integer)] :returns Number (case c 1 (check-arg x (number? x) \"a number\") (inc x)) 1)")]
    [InlineData("(defn f [x] :returns Number (try (check-arg x (number? x) \"a number\") (catch Exception e (inc x))) 1)")]
    public void A_check_says_nothing_of_what_comes_before_or_around_it(string source) =>
        Assert.Single(Errors(source));

    private const string Takes = "(defn takes [(xs :type (Seq Any))] :returns Integer (count xs))\n";

    private const string Graph = "(deftype Graph {:nodes (Seq Keyword)})\n";

    private const string IsGraph = "(defn graph? [x] :returns Boolean (and (hash-map? x) (has? x :nodes)))\n";

    [Theory]
    [InlineData("(defn f [] :returns Integer (let [a '()] (takes a)))")]
    [InlineData("(defn f [(b :type Boolean)] :returns Integer (takes (if b '() '(a \"b\" (c)))))")]
    [InlineData("(defn f [] :returns (List Integer) '(1 2))")]
    public void A_quoted_list_has_a_type(string source) => Assert.Empty(Errors(Takes + source));

    [Theory]
    [InlineData("(defn f [x] :returns Integer (check-arg x (graph? x) \"a graph\") (takes (keys x)))")]
    [InlineData("(defn f [x] :returns Integer (if (graph? x) (takes (keys x)) 0))")]
    public void A_predicate_of_the_program_narrows_as_its_test_would(string source) =>
        Assert.Empty(Errors(Takes + IsGraph + source));

    [Theory]
    [InlineData("(defn ok? [x] :returns Boolean (has? x :nodes))\n(defn f [x] :returns Integer (check-arg x (ok? x) \"ok\") (takes (keys x)))")]
    [InlineData("(defn f [x] :returns Integer (if (graph? x) 0 (takes (keys x))))")]
    [InlineData("(defn g? [x y] :returns Boolean (hash-map? y))\n(defn f [x] :returns Integer (if (g? x x) (takes (keys x)) 0))")]
    public void A_predicate_says_no_more_than_its_test(string source) =>
        Assert.Single(Errors(Takes + IsGraph + source));

    [Theory]
    [InlineData("(defn p? [x] :returns Boolean (and (hash-map? x) (p? x)))")]
    [InlineData("(defn p? [x] :returns Boolean (and (hash-map? x) (not (q? x))))\n(defn q? [x] :returns Boolean (and (p? x) true))")]
    public void A_predicate_that_calls_itself_is_followed_once(string predicates) =>
        Assert.Empty(Errors(Takes + predicates + "\n(defn f [x] :returns Integer (if (p? x) (takes (keys x)) 0))"));

    [Theory]
    [InlineData("(defn f [(g :type (or Graph nil))] :returns Integer (takes (get g :nodes)))")]
    [InlineData("(deftype Partial {:nodes (Optional (Seq Keyword))})\n(defn f [(g :type Partial)] :returns Integer (takes (get g :nodes)))")]
    public void Get_that_may_give_nil_is_reported_as_the_keyword_is(string source) =>
        Assert.Equal("may-be-nil", Assert.Single(Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", "(language :types :strict)\n" + Takes + Graph + source), f => f.Severity == 1).Code);

    [Theory]
    [InlineData("(defn f [(g :type Graph)] :returns (Seq Keyword) (get g :nodes))")]
    [InlineData("(defn f [(g :type Graph)] :returns (Seq Keyword) (get g :nodes '()))")]
    public void Get_of_a_keyword_is_typed_from_a_shape(string source) => Assert.Empty(Errors(Graph + source));

    [Fact]
    public void Get_of_a_keyword_can_be_refused_as_the_keyword_can() =>
        Assert.Single(Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp",
            Graph + "(defn f [(g :type Graph)] :returns Integer (get g :nodes))"), f => f.Severity == 1);

    [Fact]
    public void The_rest_parameter_of_a_macro_is_a_list() => Assert.Empty(Errors("(defmacro f [& xs] (first xs))"));

    [Theory]
    [InlineData("(defn f [x] x)")]
    [InlineData(Colour + "(defn f [(c :type Colour)] :returns Integer (match c :red 1))")]
    [InlineData("(defn f [(n :type Integer)] :returns Integer n)\n(defn g [x] :returns Integer (f x))")]
    public void Nothing_is_said_outside_strict_mode(string source) =>
        Assert.Empty(Found("(language :types :loose)\n" + source));

    [Fact]
    public void A_result_that_cannot_be_worked_out_has_to_be_declared()
    {
        var found = Assert.Single(Errors("(defn id [x] x)"));
        Assert.Equal("Result of unknown type", found.Whole!.Title);
    }

    [Theory]
    [InlineData("(defn f [x] :returns Any x)")]
    [InlineData("(defn f [x] (throw \"no\"))")]
    [InlineData("(defmacro m [x] x)")]
    public void A_result_that_need_not_be_written(string source) => Assert.Empty(Errors(source));

    [Theory]
    [InlineData("(defn f [] 1)", "(defn f [] :returns Integer 1)")]
    [InlineData("(define (f) \"a\")", "(define (f) :returns String \"a\")")]
    [InlineData("(def f (fn [] true))", "(def f (fn [] :returns Boolean true))")]
    public void An_inferred_result_is_shown_with_a_fix_that_writes_it(string source, string expected)
    {
        var found = Assert.Single(Found("(language :types :strict)\n" + source));
        Assert.Equal(4, found.Severity);
        Assert.Equal(expected, Fixed(source, found));
    }

    private const string Nap = "(defn nap [(n :type Integer)] :returns Integer n)\n";

    [Theory]
    [InlineData("(defn g [x] :returns Integer (nap x))", "(defn g [(x :type Integer)] :returns Integer (nap x))")]
    [InlineData("(defn load [] :returns Any 1)\n(nap (load))", "(defn load [] :returns Any 1)\n(nap (expect Integer (load)))")]
    [InlineData("(defn load [] :returns Any 1)\n(nap (:b (load)))", "(defn load [] :returns Any 1)\n(nap (expect Integer (:b (load))))")]
    public void An_unknown_value_is_not_given_to_a_typed_parameter(string source, string expected)
    {
        var found = Assert.Single(Errors(Nap + source));
        Assert.Equal("Unknown value", found.Whole!.Title);
        Assert.Equal(Nap + expected, Fixed(Nap + source, found));
    }

    [Theory]
    [InlineData("(defn g [x] :returns Integer (nap (expect Integer x)))")]
    [InlineData("(defn g [x] :returns Integer (if (matches? Integer x) (nap x) 0))")]
    [InlineData("(defn g [(x :type Integer)] :returns Integer (nap x))")]
    [InlineData("(dotimes [i 3] (nap i))")]
    [InlineData("(defn twice [x] :returns Any x)\n(map twice [1 2])")]
    [InlineData("(println (System.Environment/GetEnvironmentVariable \"A\"))")]
    public void A_known_value_is(string source) => Assert.Empty(Errors(Nap + source));

    [Theory]
    [InlineData("(defn n [] :returns Integer 1)\n(defn f [n] :returns Integer (nap n))")]
    [InlineData("(defn f [n] :returns Integer (nap n))\n(defn n [] :returns Integer 1)")]
    [InlineData("(defn n [] :returns Integer 1)\n(defn f [(m :type Any)] :returns Integer (let [n m] (nap n)))")]
    public void An_unknown_local_named_like_a_function_of_the_file_is_reported(string source) =>
        Assert.Equal("Unknown value", Assert.Single(Errors(Nap + source)).Whole!.Title);

    [Fact]
    public void An_unknown_value_is_not_given_to_a_library_function()
    {
        var found = Assert.Single(Errors("(defn f [x] :returns Any (inc x))"));
        Assert.Equal("Unknown value", found.Whole!.Title);
    }

    [Fact]
    public void The_type_that_expect_checks_is_held_to() =>
        Assert.Single(Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", "(language :types :strict)\n" + Nap + "(defn g [x] :returns Integer (nap (expect String x)))")
            .ToList(), f => f.Code == "wrong-type");

    [Theory]
    [InlineData(Colour + "(defn f [(c :type Colour)] :returns Integer (match c :red 1 :green 2))", ":blue")]
    [InlineData(Colour + "(defn f [(c :type Colour)] :returns Integer (match c (or :red :green) 2 :blue :when false 1))", ":blue")]
    [InlineData(Colour + "(defn f [(c :type (or Colour nil))] :returns Integer (match c (or :red :green :blue) 1))", "nil")]
    [InlineData(Shape + "(defn f [s] :returns Integer (match s (Circle r) 1))", "Square")]
    [InlineData("(require lispish.results :as results)\n(defn f [s] :returns Integer (match s (results/Some v) 1))", "None")]
    public void A_match_has_to_cover_every_case(string source, string missing)
    {
        var found = Assert.Single(Errors(source));
        Assert.Equal($"match: not exhaustive, missing {missing}", found.Whole!.Text);
        Assert.Empty(Errors(Fixed(source, found)));
    }

    [Theory]
    [InlineData(Colour + "(defn f [(c :type Colour)] :returns Integer (match c :red 1 :else 2))")]
    [InlineData(Colour + "(defn f [(c :type Colour)] :returns Integer (match c :red 1 other 2))")]
    [InlineData(Colour + "(defn f [(c :type Colour)] :returns Integer (match c :red 1 :GREEN 2 :blue 3))")]
    [InlineData(Shape + "(defn f [s] :returns Integer (match s (Circle r) 1 (Square s) 2))")]
    [InlineData(Shape + "(defn f [s] :returns Integer (match s (Circle 1) 1 (Square s) 2 :else 0))")]
    public void A_match_that_covers_every_case(string source) => Assert.Empty(Errors(source));

    [Theory]
    [InlineData("(def (n :type Integer) 5)")]
    [InlineData("(defmeta route \"Where.\" [(path :type String)] :on #{:function} :repeats true)")]
    [InlineData(Colour + "(defn f [(c :type Colour)] :returns Any (-> c (match :red 1 :green 2 :blue 3)))")]
    [InlineData(Shape + "(defn f [s] :returns Integer (match s (Circle true) 1 (Circle false) 2 (Square x) 3))")]
    public void Nothing_wrong(string source) => Assert.Empty(Errors(source));

    [Theory]
    [InlineData(Shape + "(defn f [s] :returns Integer (match s (Circle 1) 1 (Square x) 2))", "Match does not cover every case")]
    [InlineData("(defn f [(c :type (one-of \"a\" \"b\"))] :returns Integer (match c \"a\" 1))", "Match does not cover every case")]
    [InlineData(Nap + "(defn f [x] :returns Integer (-> x (nap)))", "Unknown value")]
    [InlineData(Nap + "(def m (mutable-dict (:a 1)))\n(->> m :a nap)", "Unknown value")]
    public void Something_wrong(string source, string title) => Assert.Equal(title, Assert.Single(Errors(source)).Whole!.Title);

    [Fact]
    public void A_module_can_be_strict()
    {
        using var folder = new ScriptFolder();
        folder.Write("orders.lsp", "(module my.orders (export id))\n(language :types :strict)\n(defn id [] 1)");
        using var evaluator = new Evaluator();
        var path = System.IO.Path.Combine(folder.Path, "orders.lsp").Replace("\\", "/");
        Assert.Equal("1", evaluator.EvalAll($"(require \"{path}\" :as o)\n(o/id)").ToSyntax());
    }

    [Fact]
    public void Strict_check_of_a_module_that_is_part_of_the_language()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() =>
            evaluator.EvalAll("(require lispish.results :as results)\n(strict-check lispish.results)"));
        Assert.StartsWith("strict-check: lispish.results is not a file", error.Message);
    }

    [Fact]
    public void A_project_can_be_strict()
    {
        using var folder = new ScriptFolder();
        folder.Write("project.lsp", $"(project p (:lispish \"{LispishVersion.Current}\") (:main \"main.lsp\") (:language :types :strict))");
        folder.Write("main.lsp", "(defn id [x] x)");
        var output = new StringWriter();
        var errors = new StringWriter();
        Assert.Equal(1, Check.Run(folder.Path, output, errors));
        Assert.Contains("Result of unknown type", errors.ToString());
    }

    [Fact]
    public void Strict_takes_nothing_and_stands_at_the_top()
    {
        using var evaluator = new Evaluator();
        Assert.Equal("nil", evaluator.EvalAll("(language :types :strict)").ToSyntax());
        Assert.Throws<EvalException>(() => evaluator.EvalAll("(strict 1)"));
        Assert.Throws<EvalException>(() => evaluator.EvalAll("((fn [] (language :types :strict)))"));
    }

    [Fact]
    public void Strict_check_says_what_strict_mode_would_report()
    {
        using var evaluator = new Evaluator();
        Assert.Equal("\"Result of unknown type\"",
            evaluator.EvalAll("(defn id [x] x)\n(:title (first (strict-check)))").ToSyntax());
    }

    [Fact]
    public void Strict_check_of_a_module()
    {
        using var folder = new ScriptFolder();
        folder.Write("orders.lsp", "(module my.orders (export id))\n(defn id [x] x)");
        using var evaluator = new Evaluator();
        evaluator.EvalAll($"(require \"{System.IO.Path.Combine(folder.Path, "orders.lsp").Replace("\\", "/")}\")");
        Assert.Equal("2", evaluator.EvalAll("(:line (first (strict-check my.orders)))").ToSyntax());
    }

    [Theory]
    [InlineData("(:language :types :strict)", "(language :types :loose)\n", 0)]
    [InlineData("(:language :types :strict)", "", 1)]
    [InlineData("(:language :types :loose)", "(language :types :strict)\n", 1)]
    [InlineData("(:language :types :loose)", "", 0)]
    [InlineData("", "", 1)]
    [InlineData("", "(language :types :loose)\n", 0)]
    public void A_files_settings_come_before_its_projects(string clause, string settings, int status)
    {
        using var folder = new ScriptFolder();
        folder.Write("project.lsp", $"(project p (:lispish \"{LispishVersion.Current}\") (:main \"main.lsp\") {clause})");
        folder.Write("main.lsp", settings + "(defn id [x] x)");
        Assert.Equal(status, Check.Run(folder.Path, new StringWriter(), new StringWriter()));
    }

    [Theory]
    [InlineData("(:language :types :lose)", "Unknown value")]
    [InlineData("(:strict)", "Old clause")]
    public void An_editor_reports_what_is_wrong_in_a_project_file(string clause, string title)
    {
        var text = $"(project p (:lispish \"{LispishVersion.Current}\") (:main \"main.lsp\") {clause})";
        var found = Server.ForCheck(() => new Evaluator()).CheckText("file:///project.lsp", text);
        Assert.Equal(title, Assert.Single(found).Whole!.Title);
    }

    [Theory]
    [InlineData("(language :|", ":types")]
    [InlineData("(language :types |", ":loose")]
    public void Settings_are_completed(string source, string offered)
    {
        var cursor = source.IndexOf('|');
        using var evaluator = new Evaluator();
        var found = new Completer(evaluator).Complete(source.Remove(cursor, 1), cursor);
        Assert.Contains(offered, found.Items);
    }

    [Fact]
    public void A_scripts_first_line_is_no_form() =>
        Assert.Equal("Result of unknown type", Assert.Single(Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", "#!/usr/bin/env lispish\n(language :types :strict)\n(defn id [x] x)"),
            f => f.Code is "strict" or "bad-form").Whole!.Title);
}
