using Lispish.LanguageServer;

namespace Lispish.Tests;

[LooseByDefault]
public sealed class ArgumentRuleTests
{
    private const string Emit =
        "(defn emit [&key (format :csv :type (one-of :csv :json)) (shape :flat)]\n"
        + "  (declare (only shape :when format :json))\n  [format shape])\n";

    private const string Load =
        "(defn fetch [&key (source :net) path url]\n  (declare (require path :when source :file))\n  path)\n";

    private const string Pick =
        "(defn pick [&key (mode :loose) (role :lead :type (one-of :lead :worker :task))]\n"
        + "  (declare (limit role [:worker :task] :when mode :strict))\n  role)\n";

    private const string Read = "(defn read-it [&key path url]\n  (declare (exactly-one path url))\n  1)\n";

    private const string Most = "(defn most [&key path url]\n  (declare (at-most-one path url))\n  1)\n";

    private const string Both = "(defn both [&key user password]\n  (declare (together user password))\n  1)\n";

    [Theory]
    [InlineData(Emit, "(emit :shape :deep)", "emit: :shape is allowed only when :format is :json, but it is :csv")]
    [InlineData(Emit, "(emit :format :csv :shape :deep)", "emit: :shape is allowed only when :format is :json, but it is :csv")]
    [InlineData(Load, "(fetch :source :file)", "fetch: :path is required when :source is :file")]
    [InlineData(Pick, "(pick :mode :strict :role :lead)",
        "pick: :role must be :worker or :task when :mode is :strict, but was given :lead")]
    [InlineData(Read, "(read-it)", "read-it: give exactly one of :path and :url, but neither was given")]
    [InlineData(Read, "(read-it :path 1 :url 2)", "read-it: give exactly one of :path and :url, but :path and :url were given")]
    [InlineData(Most, "(most :path 1 :url 2)", "most: give at most one of :path and :url, but :path and :url were given")]
    [InlineData(Both, "(both :user \"a\")", "both: :user and :password go together, but :password was not given")]
    public void A_broken_rule_is_reported_the_same_before_running_and_running(string defined, string call, string message)
    {
        using var evaluator = new Evaluator();
        var ran = Assert.Throws<EvalException>(() => evaluator.EvalAll(defined + call));
        var found = Assert.Single(Found(defined + call));

        Assert.Equal(message, ran.Detail);
        Assert.Equal(ran.Diagnostic.Title, found.Title);
        Assert.Equal(ran.Diagnostic.Primary?.Text, found.Primary?.Text);
        Assert.Equal(ran.Diagnostic.Hint, found.Hint);
    }

    [Theory]
    [InlineData(Emit, "(emit)")]
    [InlineData(Emit, "(emit :format :json :shape :deep)")]
    [InlineData(Load, "(fetch)")]
    [InlineData(Load, "(fetch :source :file :path \"a\")")]
    [InlineData(Pick, "(pick :role :lead)")]
    [InlineData(Pick, "(pick :mode :strict :role :task)")]
    [InlineData(Read, "(read-it :url 2)")]
    [InlineData(Most, "(most)")]
    [InlineData(Both, "(both)")]
    [InlineData(Both, "(both :user 1 :password 2)")]
    public void A_call_that_keeps_the_rules_runs(string defined, string call)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(defined + call);
        Assert.Empty(Found(defined + call));
    }

    [Theory]
    [InlineData("(defn f [(a :type Integer) &optional b c]\n (declare (together b c))\n a)\n(f 1 2)")]
    [InlineData("(def f (fn [&optional b c] (declare (together b c)) 1))\n(f 2)")]
    [InlineData("(defn-async f [&optional b c] (declare (together b c)) 1)\n(f 2)")]
    [InlineData(Both + "(apply both [:user 1])")]
    public void Every_way_of_defining_and_calling_is_held_to_its_rules(string source)
    {
        using var evaluator = new Evaluator();
        Assert.Contains("go together", Assert.Throws<EvalException>(() => evaluator.EvalAll(source)).Detail);
    }

    [Fact]
    public void A_function_that_def_names_is_checked_before_running()
    {
        var found = Found("(def f (fn [&key a b] (declare (together a b)) 1))\n(f :a 1)");

        Assert.Equal("Argument rule", Assert.Single(found).Title);
    }

    [Theory]
    [InlineData("(defn f [& xs &key path url] (declare (exactly-one path url)) 1)\n(f :path 1)")]
    [InlineData("(defn f [&key (kind :type) path] (declare (only path :when kind :type)) 1)\n(f :path 1)")]
    [InlineData("(defn f [&key (kind :type) (path :type String)] path)\n(f :path \"a\")")]
    public void A_call_that_runs_is_not_reported(string source)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(source);
        Assert.Empty(Found(source));
    }

    [Theory]
    [InlineData("(defn f [a] (declare (onyl a :when a 1)) a)")]
    [InlineData("(defn f [&key path] (declare (at-most-one path ulr)) 1)")]
    [InlineData("(defn f [a &key b] (declare (at-most-one a b)) 1)")]
    [InlineData("(defn f [&key a b] (declare (only a b)) 1)")]
    [InlineData("(defn f [&key a] (declare (exactly-one)) 1)")]
    [InlineData("(defn f [&key a b] (declare (limit a :x :when b 1)) 1)")]
    [InlineData("(defn f [&key a] 1 (declare (exactly-one a)))")]
    [InlineData("(defn f [&key a] (declare (exactly-one a)))")]
    [InlineData("(defn f [&key path source] (declare (require path :when source file)) 1)")]
    [InlineData("(defn f [a & xs] (declare (limit xs [:a] :when a 1)) 1)")]
    public void A_wrong_rule_is_reported_where_the_function_is_defined(string source)
    {
        using var evaluator = new Evaluator();
        var ran = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
        Assert.Contains(Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source),
            f => f.Whole?.Title == ran.Diagnostic.Title);
    }

    [Theory]
    [InlineData(Emit, "(emit :format :csv :|)", "shape")]
    [InlineData(Emit, "(emit :format :csv :|", "shape")]
    [InlineData(Read, "(read-it :path 1 :|)", "url")]
    [InlineData(Read, "(read-it :path 1 :|", "url")]
    [InlineData(Most, "(most :url 1 :|", "path")]
    public void Completion_does_not_offer_an_excluded_argument(string defined, string call, string excluded)
    {
        using var evaluator = new Evaluator();
        var source = defined + call;

        var found = new Completer(evaluator).Complete(source.Replace("|", ""), source.IndexOf('|'));
        var line = new SignatureHelper(evaluator).At(source.Replace("|", ""), source.IndexOf('|'));

        Assert.DoesNotContain(":" + excluded, found.Items);
        Assert.DoesNotContain("[:" + excluded, line!.Label);
    }

    [Theory]
    [InlineData(Emit, "(emit :format :json :|", ":shape")]
    [InlineData(Emit, "(emit :|", ":shape")]
    [InlineData(Read, "(read-it :|", ":url")]
    public void Completion_offers_what_the_rules_still_allow(string defined, string call, string offered)
    {
        using var evaluator = new Evaluator();
        var source = defined + call;

        Assert.Contains(offered, new Completer(evaluator).Complete(source.Replace("|", ""), source.IndexOf('|')).Items);
    }

    [Theory]
    [InlineData("(pick :mode :strict :role |)")]
    [InlineData("(pick :mode :strict :role |")]
    public void Completion_offers_the_values_that_a_limit_leaves(string call)
    {
        using var evaluator = new Evaluator();
        var source = Pick + call;

        var found = new Completer(evaluator).Complete(source.Replace("|", ""), source.IndexOf('|'));

        Assert.Equal([":worker", ":task"], found.Items);
    }

    [Theory]
    [InlineData("(defn f [&key path url] (declare (|", "exactly-one")]
    [InlineData("(defn f [&key path url] (declare (|)) 1)", "exactly-one")]
    [InlineData("(defn f [&key path url] (declare (only |", "path")]
    [InlineData("(defn f [&key path url] (declare (only |)) 1)", "url")]
    [InlineData("(defn f [&key path (url :a :type (one-of :a :b))] (declare (only path :when |", "url")]
    [InlineData("(defn f [&key path (url :a :type (one-of :a :b))] (declare (only path :when url |", ":b")]
    [InlineData("(defn f [&key path (url :a :type (one-of :a :b))] (declare (limit url [|", ":b")]
    public void A_declaration_is_completed(string source, string offered)
    {
        using var evaluator = new Evaluator();

        var found = new Completer(evaluator).Complete(source.Replace("|", ""), source.IndexOf('|'));

        Assert.Contains(offered, found.Items);
    }

    [Fact]
    public void A_rule_has_signature_help()
    {
        using var evaluator = new Evaluator();
        var source = "(defn f [&key path url] (declare (only ";

        Assert.StartsWith("(only name... :when", new SignatureHelper(evaluator).At(source, source.Length)?.Label);
    }

    [Fact]
    public void The_signature_record_holds_the_rules()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Pick + Read);

        Assert.Equal("(limit role [:worker :task] :when mode :strict)",
            evaluator.EvalAll("(first (:rules (first (signature pick))))").ToSyntax().Trim('"'));
    }

    private static List<Diagnostic> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Severity == 1).Select(f => f.Whole!)
    ];
}
