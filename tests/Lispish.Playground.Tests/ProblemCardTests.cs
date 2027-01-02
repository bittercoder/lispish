namespace Lispish.Playground.Tests;

public class ProblemCardTests
{
    [Fact]
    public void Every_problem_in_the_error_cases_has_what_the_card_shows()
    {
        var folder = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(folder, "tests", "Lispish.Tests", "ErrorCases")))
            folder = Path.GetDirectoryName(folder) ?? throw new DirectoryNotFoundException("ErrorCases");
        var checker = new PlaygroundChecker();

        var problems = Directory.GetFiles(Path.Combine(folder, "tests", "Lispish.Tests", "ErrorCases"), "*.lsp")
            .SelectMany(file => checker.Check(File.ReadAllText(file)).Select(p => (Case: Path.GetFileName(file), Problem: p)))
            .ToList();

        Assert.NotEmpty(problems);
        Assert.All(problems, p =>
        {
            Assert.True(p.Problem.Title is not (null or "" or "Problem"), $"{p.Case} has no title");
            Assert.True(p.Problem.Headline.Length > 0 && !p.Problem.Headline.Contains('\n'), $"{p.Case}: {p.Problem.Headline}");
        });
    }

    [Fact]
    public void A_value_out_of_bounds_says_which_bound()
    {
        var found = Assert.Single(_checker.Check("(defn f [(n :type (Integer :min 1))] n)\n(f 0)"));

        Assert.Equal("Value not allowed", found.Title);
        Assert.Equal("`n` must be at least 1", found.Headline);
        Assert.Equal("0", found.Actual);
    }

    [Fact]
    public void A_constraint_of_the_programs_own_says_it_with_its_error()
    {
        var found = Assert.Single(_checker.Check("""
            (defconstraint even-number :on Integer [] :check (fn [n] (even? n)) :error (fn [n] "must be even"))
            (defn f [(n :type (Integer :even-number))] n)
            (f 3)
            """));

        Assert.Equal("`n` must be even", found.Headline);
    }

    [Theory]
    [InlineData("(defn f [(n :type Integer)] n)\n(f \"a\")", "`n` must be an Integer")]
    [InlineData("(defn f [(n :type Integer)] n)\n(f nil)", "`n` cannot be nil")]
    [InlineData("(defn f [(n :type (or Integer String nil))] n)\n(f :a)", "`n` must be an Integer, a String or nil")]
    [InlineData("(defn f [(n :type (List Integer))] n)\n(f :a)", "`n` must be of type `(List Integer)`")]
    [InlineData("(defn f [n] :returns Integer n)\n(defn g [] :returns Integer (f 1 2))", "`f` takes 1 argument, not 2")]
    [InlineData("(first 5)", "`coll` must be a sequence or nil")]
    [InlineData("(defrecord Circle [r])\n(Circle?)", "`Circle?` takes 1 argument, not 0")]
    [InlineData("(defn f [x] (inc x))", "The type of `x` is unknown")]
    [InlineData("(defn f [x] x)", "What `f` returns is unknown")]
    [InlineData("(defn f [(s :type String)] :returns Integer 1)\n(map f (list 1 2))",
        "`map` gives an Integer to a function that takes a String")]
    [InlineData("(defn f [(n :type Integer)] n)\n(defn g [(s :type String)] (f s))", "`n` must be an Integer")]
    [InlineData("(defn f [] :returns Integer \"a\")", "`f` must return an Integer")]
    [InlineData("(def (x :type Integer) \"a\")", "`x` must be an Integer")]
    [InlineData("(defn f [(m :type {:a Integer})] m)\n(f {:a \"b\"})", "Key :a of m must be an Integer")]
    [InlineData("(defn f [(m :type {:a Integer})] m)\n(f {})", "`m` has no `:a` key")]
    [InlineData("(defn f [(v :type (List Integer))] v)\n(f (list 1 \"b\"))", "Item 2 of v must be an Integer")]
    public void A_problem_has_a_plain_headline(string program, string headline) =>
        Assert.Contains(headline, _checker.Check(program).Select(p => p.Headline));

    [Fact]
    public void A_type_in_the_advice_is_code() =>
        Assert.Equal("Pass a value of type `(or Seq String nil)` in its place.",
            Assert.Single(_checker.Check("(count 5)")).Hint);

    [Fact]
    public void A_headline_is_never_only_about_this()
    {
        var found = Assert.Single(_checker.Check(
            "(language :types :strict)\n(require lispish.stm :as stm)\n(def words (stm/queue-of String))\n(stm/put! words 5)"));

        Assert.False(found.Headline.StartsWith("this ", StringComparison.Ordinal), found.Headline);
    }

    [Fact]
    public void Names_in_the_advice_are_code_and_the_declaration_is_linked()
    {
        const string program = "(defn f [(cups :type Integer)] cups)\n(f \"a\")";

        var found = Assert.Single(_checker.Check(program));

        Assert.Equal("Give `cups` a value that fits, or change its declared type.", found.Hint);
        var place = Assert.Single(found.Related);
        Assert.Equal("cups is declared here", place.Message);
        Assert.InRange(place.Start, 0, program.IndexOf('\n'));
    }

    [Fact]
    public void A_lazy_sequence_where_a_list_is_wanted_says_so()
    {
        var found = Assert.Single(_checker.Check("(defn f [(xs :type List)] xs)\n(f (map inc [1 2]))"));

        Assert.Contains("lazy", found.Headline);
    }

    [Fact]
    public void A_name_that_is_an_article_is_left_in_the_advice()
    {
        var found = _checker.Check(
            "(language :types :strict)\n(defn f [(n :type Integer)] n)\n(defn g [(a :type (or Integer nil))] (f a))");

        Assert.Contains(found, p => p.Hint?.StartsWith("Give a value for nil", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void Advice_past_a_bound_says_what_would_fit()
    {
        var found = Assert.Single(_checker.Check("(defn f [(n :type (Integer :min 1))] n)\n(f 0)"));

        Assert.Equal("Pass 1 or more, or change the type of `n`.", found.Hint);
    }

    private readonly PlaygroundChecker _checker = new();
}
