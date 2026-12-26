using Lispish;
using Data = Lispish.Tests.FrameLazyTests.Data;

namespace Lispish.Tests;

/// <summary>What f/explain prints of a lazy plan.</summary>
// Runs alone: what it reads is printed to the console, which is the whole process's.
[TestClass(DisableParallelization = true)]
public class FrameExplainTests
{
    [Theory]
    [InlineData("(f/where (= :region \"north\"))\n(f/select :product)", "2 of 6 columns: :region :product", null)]
    [InlineData("(f/agg :n (count))", "0 of 6 columns", null)]
    [InlineData("(f/group-by :region)\n(f/agg :u (sum :units))", "2 of 6 columns: :region :units", null)]
    public void A_scan_reads_only_the_columns_that_the_plan_uses(string steps, string reads, string? _)
    {
        using var data = new Data();
        var printed = Explained(data, $"(-> (f/scan SALES) {steps})");
        Assert.Contains("reading " + reads.Split(':')[0].TrimEnd(), printed);
        if (reads.Contains(':')) Assert.Contains(reads[reads.IndexOf(':')..], printed);
    }

    internal static string Explained(Data data, string plan)
    {
        using var evaluator = new Evaluator();
        var output = new StringWriter();
        var saved = Console.Out;
        Console.SetOut(output);
        try
        {
            evaluator.EvalAll(data.Program($"(f/explain {plan})"));
        }
        finally
        {
            Console.SetOut(saved);
        }

        return output.ToString().ReplaceLineEndings("\n");
    }

    [Fact]
    public void Explain_shows_the_steps_in_the_order_they_run_with_the_filter_moved_earlier()
    {
        using var data = new Data();
        var printed = Explained(data, """
            (-> (f/scan SALES :types {:units :int :price :double :code :string})
                (f/with :cost (* :price 2.0))
                (f/sort-by :code)
                (f/where (> :units 0))
                (f/select :product :cost))
            """);
        var lines = printed.TrimEnd().Split('\n');
        Assert.StartsWith("scan \"", lines[0]);
        Assert.Equal("where (> :units 0)  ; moved before sort-by and with", lines[1]);
        Assert.Equal(["sort-by :code  ; holds every row", "select :product :cost"], lines[3..]);
    }

    [Fact]
    public void A_filter_that_could_change_the_result_stays_where_it_is()
    {
        using var data = new Data();
        var printed = Explained(data, "(-> (f/scan SALES) (f/with :t (double :units)) (f/where (> :units 0)))");
        Assert.DoesNotContain("moved", printed);
    }

    [Fact]
    public void A_filter_of_one_side_of_a_join_runs_on_that_side()
    {
        using var data = new Data();
        var printed = Explained(data,
            "(-> (f/scan SALES :types {:region :string}) (f/join (f/scan PEOPLE :types {:region :string :manager :string}) :on :region) (f/where (= :manager \"Ada\")))");
        var lines = printed.TrimEnd().Split('\n');
        Assert.Equal("  where (= :manager \"Ada\")  ; moved before join", lines[^1]);
    }

    [Theory]
    [InlineData("(f/sort-by (f/scan SALES) :units)", "sort-by :units  ; holds every row")]
    [InlineData("(f/where (f/scan SALES) (> :units (mean :units)))", "where (> :units (mean :units))  ; holds every row")]
    [InlineData("(f/agg (f/scan SALES) :n (count) :m (median :units))", "agg :n (count) :m (median :units)  ; holds every value for median")]
    [InlineData("(f/agg (f/group-by (f/scan SALES) :region) :n (count))", "agg :n (count)  ; holds a row for each group")]
    [InlineData("(f/group-by (f/scan SALES) :region)", "group-by :region  ; holds every row")]
    [InlineData("(f/tail (f/scan SALES) 3)", "tail 3  ; holds the last 3 rows")]
    [InlineData("(f/distinct (f/scan SALES))", "distinct  ; holds every row")]
    [InlineData("(f/join (f/scan SALES) (f/read PEOPLE) :on :region)", "join :on :region  ; holds the right side")]
    [InlineData("(f/scan JSON)", "; read whole")]
    public void Explain_says_what_a_step_holds(string plan, string says)
    {
        using var data = new Data();
        Assert.Contains(says, Explained(data, plan));
    }
}
