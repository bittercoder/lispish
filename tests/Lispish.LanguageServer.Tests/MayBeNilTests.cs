namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class MayBeNilTests
{
    private const string Takes = "(defn take-text [(s :type String)] :returns String s)\n";

    private static IReadOnlyList<Finding> Found(string text, bool strict = true) =>
        new Checker(() => new Evaluator(), strict: strict).CheckText(Takes + text);

    [Theory]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (take-text x))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns String x)")]
    [InlineData("(defn f [(x :type (or (List String) nil))] :returns (List String) (cons \"a\" x) x)")]
    [InlineData("(defn f [(x :type (List (or String nil)))] :returns (List String) x)")]
    [InlineData("(defn f [(x :type (or Boolean nil))] :returns String (if x \"a\" \"b\"))")]
    [InlineData("(defrecord Note [(text :type String)])\n(defn f [(n :type (or Note nil))] :returns String (take-text (:text n)))")]
    public void Strict_mode_reports_a_value_that_may_be_nil_under_its_own_code(string text) =>
        Assert.Equal("may-be-nil", Assert.Single(Found(text)).Code);

    [Theory]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (take-text x))")]
    [InlineData("(defn f [(x :type (or Integer nil))] :returns Integer (+ x 1))")]
    public void Without_strict_mode_nothing_is_said_of_it(string text) => Assert.Empty(Found(text, strict: false));

    [Theory]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (take-text (?? x \"\")))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (if (some? x) (take-text x) \"\"))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (if-let [y x] (take-text y) \"\"))")]
    public void What_has_been_tested_is_not_reported(string text) => Assert.Empty(Found(text));

    [Theory]
    [InlineData("(defn f [(xs :type (List String)) ] :returns String (loop [x (first xs) done false] (if done (take-text x) (recur nil true))))")]
    [InlineData("(defn f [(xs :type (List (List (or String nil))))] :returns (List String) (cons \"a\" (first xs)))")]
    public void A_nil_that_a_lookup_does_not_account_for_is_reported(string text) =>
        Assert.Contains(Found(text), found => found.Code == "may-be-nil");

    [Theory]
    [InlineData("(defn f [(xs :type (List String))] :returns String (take-text (first xs)))")]
    [InlineData("(defn f [(xs :type (List String))] :returns String (let [a (nth 0 xs)] (take-text a)))")]
    [InlineData("(defn f [(xs :type (List String))] :returns String (second xs))")]
    public void The_nil_of_a_lookup_has_a_code_of_its_own(string text) =>
        Assert.Equal("nil-lookup", Assert.Single(Found(text)).Code);

    [Theory]
    [InlineData("(defunion Expr<T> (lit (value :type T)))\n(defn run<T> [(e :type (Expr T))] :returns Integer 1)\n(defn f [(e :type (Expr Integer))] :returns Integer (run e))")]
    public void A_type_that_only_is_not_wholly_known_is_not_taken_to_be_nil(string text) =>
        Assert.DoesNotContain(Found(text), found => found.Code == "may-be-nil");

    private const string Person = "(deftype P {:name (or String nil) :nick (Optional String)})\n(deftype Q {:name String})\n";

    [Theory]
    [InlineData("(defn f [(p :type P)] :returns String (if (some? (:name p)) (:name p) \"x\"))")]
    [InlineData("(defn f [(p :type P)] :returns String (if (nil? (get p :name)) \"x\" (get p :name)))")]
    [InlineData("(defn f [(p :type P)] :returns String (if (has? p :nick) (:nick p) \"x\"))")]
    [InlineData("(defn f [(p :type P)] :returns String (if (not= (:name p) nil) (take-text (:name p)) \"x\"))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (when (nil? x) (raise-error \"no\")) x)")]
    [InlineData("(defn f [(p :type P)] :returns String (unless (some? (:nick p)) (raise-error \"no\")) (:nick p))")]
    public void A_key_or_name_that_a_test_has_ruled_nil_out_of_is_not_reported(string text) => Assert.Empty(Found(Person + text));

    [Theory]
    [InlineData("(defn f [(p :type P)] :returns String (if (has? p :name) (:name p) \"x\"))", "may-be-nil")]
    [InlineData("(defn f [(p :type P) (q :type P)] :returns String (if (some? (:name p)) (:name q) \"x\"))", "may-be-nil")]
    [InlineData("(defn f [(p :type P)] :returns String (:nick p))", "may-be-nil")]
    [InlineData("(defn f [(p :type (or Q nil))] :returns String (:name p))", "may-be-nil")]
    [InlineData("(defn f [(xs :type (List Q))] :returns String (:name (first xs)))", "nil-lookup")]
    [InlineData("(defrecord O [(id :type String)])\n(defn f [(xs :type (List O))] :returns String (:id (first xs)))", "nil-lookup")]
    [InlineData("(defn f [(xs :type (List String)) (b :type Boolean)] :returns String (if b (first xs) \"a\"))", "nil-lookup")]
    [InlineData("(defn f [(xs :type (List String)) (b :type Boolean)] :returns String (cond b (first xs) :else \"a\"))", "nil-lookup")]
    [InlineData("(defn f [(xs :type (List String)) (y :type (or String nil))] :returns String (?? y (first xs)))", "nil-lookup")]
    [InlineData("(defn f [(xs :type (List String)) (b :type Boolean)] :returns String (if b (first xs) nil))", "may-be-nil")]
    public void A_nil_that_is_kept_is_reported_as_what_gave_it(string text, string code) =>
        Assert.Equal(code, Assert.Single(Found(Person + text)).Code);

    [Theory]
    [InlineData("(defn f [(x :type (or String nil))] :returns String x)", "Declare :returns (or String nil)")]
    [InlineData("(defn g [(s :type String)] :returns Integer 1)\n(defn f [(x :type (or String nil))] :returns Integer (g x))", "Declare s as (or String nil)")]
    [InlineData("(defn f [(x :type (or String Integer))] :returns String x)", "Declare :returns (or String Integer)")]
    public void A_wider_declaration_is_offered_as_a_fix(string text, string title)
    {
        var fix = Assert.Single(Assert.Single(Found(text)).Fixes);

        Assert.Equal(title, fix.Title);
        var (start, end, written) = Assert.Single(fix.Edits);
        var whole = Takes + text;
        Assert.Empty(new Checker(() => new Evaluator(), strict: true).CheckText(whole[..start] + written + whole[end..]));
    }

    [Fact]
    public void A_field_declared_in_another_file_is_not_rewritten_here()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(folder, "shapes.lsp"), "(defrecord R [(x :type String)])\n");
        var main = Path.Combine(folder, "main.lsp");
        // String is written here at the line and column where the record has it.
        File.WriteAllText(main, "(def abcdefghijkl \"\") ;String\n(load \"shapes.lsp\")\n(defn f [(y :type (or String nil))] (R y))\n");
        var checker = new Checker(() => new Evaluator(), strict: true);
        checker.Folder(folder);

        var found = checker.Check(main).Findings.Where(f => f.Code == "may-be-nil");

        Assert.Empty(Assert.Single(found).Fixes);
    }
}
