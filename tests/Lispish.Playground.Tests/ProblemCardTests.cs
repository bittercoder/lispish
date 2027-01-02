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
        Assert.Equal("n must be at least 1", found.Headline);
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

        Assert.Equal("n must be even", found.Headline);
    }

    private readonly PlaygroundChecker _checker = new();
}
