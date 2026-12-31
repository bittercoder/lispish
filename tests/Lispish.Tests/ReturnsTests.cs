namespace Lispish.Tests;

public class ReturnsTests
{
    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code) => Assert.Throws<EvalException>(() => Run(code)).Detail;

    [Theory]
    [InlineData("(defn f [x] :returns Int32 x) (f 1)", "1")]
    [InlineData("(defn f \"doc\" [x] :returns Int32 x) (f 1)", "1")]
    [InlineData("(defn f [x] :returns Int32 \"doc\" x) (f 1)", "1")]
    [InlineData("((fn [x] :returns (or String nil) x) nil)", "nil")]
    [InlineData("(defn-async f [x] :returns Integer x) (await (f 2))", "2")]
    [InlineData("(defn f [n] :returns Integer (if (> n 0) (recur (- n 1)) n)) (f 100000)", "0")]
    [InlineData("(defn f [n] :returns Integer (if (> n 0) (f (- n 1)) n)) (f 100000)", "0")]
    [InlineData("(defmacro m [x] :returns Integer x) (m (+ 1 2))", "3")]
    [InlineData("(defmacro m [n] :returns Symbol `(def ~n 1)) (m a) a", "1")]
    [InlineData("(defn f [] :returns) (f)", ":returns")]
    public void A_result_that_fits_is_given(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(defn f [x] :returns Int32 x) (f \"a\")", "f: the result must be Int32, but is \"a\", a String")]
    [InlineData("(map (fn [x] :returns Boolean x) (list 1))", "the function: the result must be Boolean, but is 1, an Integer")]
    [InlineData("(defn g [] \"a\") (defn f [] :returns Int32 (g)) (f)", "f: the result must be Int32, but is \"a\", a String")]
    [InlineData("(defn f [n] :returns Integer (if (> n 0) (g (- n 1)) n)) (defn g [n] (if (> n 0) (f (- n 1)) \"x\")) (f 1001)", "f: the result must be Integer, but is \"x\", a String")]
    [InlineData("(defn-async f [] :returns Int32 \"a\") (await (f))", "f: the result must be Int32, but is \"a\", a String")]
    [InlineData("(defn-async g [] \"a\") (defn-async f [] :returns Int32 (await (g))) (await (f))", "f: the result must be Int32, but is \"a\", a String")]
    [InlineData("(defn-async g [] :returns Int32 \"a\") (defn-async f [] (await (g))) (await (f))", "g: the result must be Int32, but is \"a\", a String")]
    [InlineData("(defmacro m [] :returns Integer \"a\") (m)", "m: the result must be Integer, but is \"a\", a String (in expansion of m)")]
    public void A_result_that_does_not_fit_fails(string code, string message) => Assert.Equal(message, Fails(code));

    [Theory]
    [InlineData("(defn f [x] :returns Int32 x)", "Int32", "known")]
    [InlineData("(defn-async f [] :returns (List String) (list))", "(List String)", "known")]
    [InlineData("(defn f [x] :returns (where Integer even? \"even\") x)", "(where Integer even? \\\"even\\\")", "checked")]
    [InlineData("(defmacro f [] :returns Integer 1)", "Integer", "known")]
    public void A_signature_says_what_is_returned(string code, string result, string knowledge) =>
        Assert.Equal($"(\"{result}\" :{knowledge} nil)",
            Run(code + " (let [s (first (signature f))] (list (:result s) (:knowledge s) (:reason s)))"));

    [Fact]
    public void A_signature_says_why_a_result_is_unknown() => Assert.Equal("\"f does not say what it returns\"",
        Run("(defn f [x] x) (:reason (first (signature f)))"));

    [Theory]
    [InlineData("(defn f [] :returns (List String) (list)) (infer (f))", "{:knowledge :known :type (List String)}")]
    [InlineData("(infer (inc 1))", "{:knowledge :known :type Number}")]
    public void Infer_reads_a_declared_result(string code, string expected) =>
        Assert.Equal("true", Run(code.Replace("(infer", "(def r (infer") + $") (= r (quote {expected}))"));
}

public class ReturnsEditorTests
{
    private static string Line(string text, int? cursor = null)
    {
        using var evaluator = new Evaluator();
        var line = new SignatureHelper(evaluator).At(text, cursor ?? text.Length)!;
        return $"{line.Label} | {line.Result}";
    }

    [Theory]
    [InlineData("(defn f [x] :returns (List String) (list x)) (f ", "(f x) | Returns (List String).")]
    [InlineData("(defn f [x] \"doc\" :returns Int32 x) (f ", "(f x) | Returns Int32.")]
    [InlineData("(defn f [x] :returns (where Integer even? \"even\") x) (f 1", "(f x) | Returns (where Integer even? \"even\"), checked when it runs.")]
    [InlineData("(defn f [x] x) (f ", "(f x) | Returns: unknown until it runs, as f does not say what it returns. Write :returns and a type after its parameters.")]
    [InlineData("(inc ", "(inc x) | Types: x Number. Returns Number.")]
    public void A_signature_says_what_is_returned(string text, string expected)
    {
        Assert.Equal(expected, Line(text));
        Assert.Equal(expected, Line(text + ")", text.Length));
    }

    [Fact]
    public void A_form_says_nothing_of_a_result() => Assert.Equal("", Line("(if true ").Split("| ")[1]);

    [Fact]
    public void Doc_says_what_is_returned()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defn f [x] :returns Int32 x)");
        Assert.Contains("Returns Int32.", evaluator.EvalAll("(doc-string 'f)").ToSyntax());
        Assert.Contains("Returns Int32.", new Completer(evaluator).Documentation("f")!);
        Assert.Contains("Returns Int32.", new Completer(evaluator).Documentation("g", "(defn g [] :returns Int32 1) (g")!);
    }

    [Theory]
    [InlineData("(defn f [] :returns ")]
    [InlineData("(defn f [] :returns (List ")]
    [InlineData("((fn [x] :returns ")]
    public void A_type_completes_after_returns(string text)
    {
        using var evaluator = new Evaluator();
        foreach (var written in new[] { text, text + ")" })
            Assert.Contains("String", new Completer(evaluator).Complete(written, text.Length).Items);
    }

    [Theory]
    [InlineData("(defn f [] :returns String 1)", "the default")]
    [InlineData("(defn f [] :returns Int32 \"a\")", "this call of f gives a String")]
    public void A_result_is_judged_before_running(string code, string message)
    {
        if (message == "the default") message = "this call of f gives an Integer";
        using var evaluator = new Evaluator();
        Assert.Contains(message, evaluator.EvalAll($"(map :message (check {code}))").ToSyntax()
            .Replace("\\\"", "\""));
    }

    [Fact]
    public void A_declared_result_is_judged_as_an_argument()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defn g [] :returns String \"a\") (defn f [(n :type Integer)] n)");
        Assert.Contains("this is declared String", evaluator.EvalAll("(map :message (check (f (g))))").ToSyntax());
    }

    [Theory]
    [InlineData("(defn f [(s :type Int32)] :returns Strin s)", "no type has this name")]
    [InlineData("(defrecord P [x]) (defn f [] :returns P (P 1)) (f)", "")]
    public void The_name_after_returns_is_a_type(string code, string found)
    {
        using var evaluator = new Evaluator();
        var said = evaluator.EvalAll($"(map :message (check (do {code})))").ToSyntax();
        if (found.Length == 0) Assert.Equal("()", said);
        else Assert.Contains(found, said);
    }
}

public class UnknownsAndNilTests
{
    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    [Fact]
    public void Unknowns_lists_what_has_no_type_the_worked_out_fixes_first() => Assert.Equal(
        "((b \"Write :returns Integer after its parameters.\") (a \"Write :returns and a type after its parameters.\") (a \"Write (x :type T) in place of x, with the type that it takes.\"))",
        Run("(defn a [x] x) (defn b [] 1) (defn c [(x :type Int32)] :returns Int32 x) (map (fn [u] (list (:in u) (:fix u))) (unknowns))"));

    // The test that defunion makes for the union is not the program's to declare.
    [Fact]
    public void Unknowns_leaves_out_what_defunion_made() =>
        Assert.Equal("()", Run("(defunion R (ok v) (bad w)) (unknowns)"));

    [Fact]
    public void Unknowns_of_a_module_that_is_not_loaded() => Assert.Equal("unknowns: no module named nope has been loaded",
        Assert.Throws<EvalException>(() => Run("(unknowns nope)")).Detail);

    [Theory]
    [InlineData("(new System.Uri nil)")]
    [InlineData("(def b (new System.UriBuilder)) (set! (.Host b) nil)")]
    [InlineData("(System.String:IsNullOrEmpty nil)")]
    public void Nil_is_taken_or_refused_as_dotnet_annotates_it(string code)
    {
        // UriBuilder.Host and String.IsNullOrEmpty take null, and Uri's constructor does not.
        if (code.Contains("Uri nil")) Assert.Contains("nil", Assert.Throws<EvalException>(() => Run(code)).Detail);
        else Run(code);
    }
}

public class ReturnsReviewTests
{
    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    [Theory]
    [InlineData("(defn-async f [] :returns String \"a\") (:knowledge (infer (f)))", ":unknown")]
    [InlineData("(defn-async f [] :returns String \"a\") (defn w [] (f)) (:fix (first (unknowns)))", "\"Write :returns and a type after its parameters.\"")]
    [InlineData("(defmacro unless* [c body] :returns Any `(if ~c 0 ~body)) (defn down [n] (unless* (= n 0) (down (- n 1)))) (down 100000)", "0")]
    [InlineData("(defn elapsed [a b] (- a b)) (:fix (first (unknowns)))", "\"Write :returns and a type after its parameters.\"")]
    public void Findings_of_review(string code, string expected) => Assert.Equal(expected, Run(code));

    [Fact]
    public void A_where_test_of_each_closure_of_a_tail_chain_is_asked() => Assert.Throws<EvalException>(() => Run(
        "(defn below [limit g] (fn [x] :returns (where Integer (fn [v] (< v limit)) \"small\") (if g (g x) x))) ((below 100 (below 5 nil)) 50)"));

    [Fact]
    public void A_macro_with_only_returns_has_no_body() => Assert.Throws<EvalException>(() => Run("(defmacro m [] :returns String)"));

    [Fact]
    public void A_record_constructor_says_nothing_of_an_unknown_result()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defrecord point [x y])");
        Assert.DoesNotContain("unknown", new SignatureHelper(evaluator).At("(point ", 7)!.Result ?? "");
    }
}
