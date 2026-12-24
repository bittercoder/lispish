using Lispish;

namespace Lispish.Tests;

/// <summary>Lazy plans: f/scan, f/lazy, f/collect and f/explain, which must give what the same steps give eagerly.</summary>
[TestClass(DisableParallelization = true)]
public class FrameLazyTests
{
    private const string Sales = """
        region,product,units,price,code,day
        north,apple,3,0.5,007,2026-01-02
        south,pear,0,0.75,012,2026-02-03
        north,fig,,1.5,100,
        ,apple,8,,101,2027-03-04
        east,pear,5,0.75,102,2026-01-02
        north,apple,1,0.5,103,2026-05-05
        """;

    private const string People = """
        region,manager,units
        north,Ada,10
        south,Grace,20
        west,Alan,30
        """;

    /// <summary>A folder with the data, and a program that starts by requiring frames.</summary>
    internal sealed class Data : IDisposable
    {
        private readonly ScriptFolder _folder = new();

        public Data()
        {
            _folder.Write("sales.csv", Sales + "\n");
            _folder.Write("people.csv", People + "\n");
            _folder.Write("sales.json", "[{\"region\":\"north\",\"units\":3},{\"region\":\"south\",\"units\":4}]");
        }

        public string Path(string name) => System.IO.Path.Combine(_folder.Path, name).Replace("\\", "/");

        public string Program(string source) => $"""
            (require lispish.frames :as f)
            (define (double x) (* x 2))
            (define least 1)
            {source.Replace("SALES", $"\"{Path("sales.csv")}\"").Replace("PEOPLE", $"\"{Path("people.csv")}\"")
                .Replace("JSON", $"\"{Path("sales.json")}\"")}
            """;

        public void Dispose() => _folder.Dispose();
    }

    private static string Eval(Data data, string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(data.Program(source)).ToSyntax();
    }

    // What a frame holds, with its columns in order and their types, or what its error says.
    private static string Outcome(Data data, string frame)
    {
        try
        {
            return Eval(data, $"(define result {frame})\n(vector (f/to-csv result) (f/to-csv (f/schema result)))");
        }
        catch (EvalException error)
        {
            return "error: " + error.Detail.Replace("f/scan", "f/read");
        }
    }

    public static TheoryData<string> Pipelines() =>
    [
        "",
        "(f/where (> :units 0))",
        "(f/where (= :region \"north\")) (f/select :product :units)",
        "(f/select :product :units) (f/where (> :units least))",
        "(f/drop :code :day) (f/where (nil? :price))",
        "(f/rename :units :qty) (f/where (> :qty 1)) (f/select :qty)",
        "(f/with :total (* :units :price)) (f/where (> :units 0)) (f/select :product :total)",
        "(f/with :total (* :units :price)) (f/where (> :total 1))",
        "(f/with :units (+ :units 1)) (f/select :units :region)",
        "(f/with :twice (double :units)) (f/where (= :region \"north\"))",
        "(f/with :n 1 :m (+ :n :units)) (f/select :m)",
        "(f/sort-by :units) (f/where (= :product \"apple\")) (f/head 2)",
        "(f/sort-by (desc :price) :units) (f/select :product)",
        "(f/head 3) (f/where (> :units 0))",
        "(f/tail 3) (f/select :code)",
        "(f/where (> :units (mean :units)))",
        "(f/where (> (double :units) 2))",
        "(f/where (lambda (row) (= (get row :product) \"pear\"))) (f/select :region)",
        "(f/with :label (lambda (row) (get row :code))) (f/select :label)",
        "(f/distinct :product) (f/select :region)",
        "(f/distinct) (f/select :region)",
        "(f/drop-missing) (f/select :units)",
        "(f/drop-missing :price) (f/select :units)",
        "(f/fill-missing :units 0) (f/where (= :units 0))",
        "(f/group-by :region) (f/agg :n (count) :units (sum :units) :price (mean :price))",
        "(f/group-by :region) (f/agg :n (count))",
        "(f/agg :n (count))",
        "(f/agg :codes (n-distinct :code) :latest (max :day))",
        "(f/group-by (:year (.Year :day))) (f/agg :n (count)) (f/sort-by :n)",
        "(f/group-by :product :region) (f/agg :top (max :units)) (f/where (= :product \"apple\"))",
        "(f/describe)",
        "(f/pivot-longer #(:units :price)) (f/select :value)",
        "(f/pivot-longer #(:units :price) :names-to :what) (f/where (= :what \"units\"))",
        "(f/pivot-wider :names-from :product :values-from :units :combine :sum) (f/select :region :apple)",
        "(f/join (f/scan PEOPLE) :on :region) (f/select :product :manager)",
        "(f/join (f/scan PEOPLE) :on :region) (f/select :units-right)",
        "(f/join (f/scan PEOPLE) :on :region :how :left) (f/where (= :region \"north\")) (f/select :manager)",
        "(f/join (f/scan PEOPLE) :on :region) (f/where (= :manager \"Ada\"))",
        "(f/join (f/scan PEOPLE) :on :region :how :right) (f/where (= :product \"apple\"))",
        "(f/join (f/scan PEOPLE) :on :region :how :full) (f/where (= :manager \"Alan\")) (f/select :region)",
        "(f/join (f/scan PEOPLE) :on :region :how :semi) (f/where (= :product \"apple\")) (f/select :units)",
        "(f/join (f/scan PEOPLE) :on :region :how :anti) (f/select :region :units)",
        "(f/join (f/scan PEOPLE) :on {:units :units}) (f/select :manager)",
        "(f/join (f/read PEOPLE) :on :region) (f/select :manager :price)",
        "(f/append (f/scan PEOPLE)) (f/select :region :manager)",
        "(f/append (f/read PEOPLE) (f/scan SALES)) (f/select :units) (f/where (> :units 1))",
        // Errors come out the same.
        "(f/where (> :region 1))",
        "(f/with :x (+ :region 1)) (f/select :x)",
        "(f/group-by :region) (f/agg :x (sum :product))",
        "(f/sort-by :units) (f/where (> (/ 1 (int :units)) 0))",
        "(f/pivot-wider :names-from :region :values-from :units)",
        "(f/join (f/scan PEOPLE) :on {:code :units})",
        "(f/join (f/scan PEOPLE) :on {:code :manager}) (f/where (= :product \"nothing\"))",
    ];

    [Theory]
    [MemberData(nameof(Pipelines))]
    public void A_scanned_plan_collects_what_the_same_steps_give(string steps)
    {
        using var data = new Data();
        Assert.Equal(Outcome(data, $"(->> (f/read SALES) (identity) {Threaded(steps).Replace("f/scan", "f/read")})"),
            Outcome(data, $"(->> (f/scan SALES) (identity) {Threaded(steps)} (f/collect))"));
    }

    // The steps threaded as the first argument, written for ->> by naming what comes in.
    private static string Threaded(string steps) =>
        steps.Length == 0 ? "" : $"((lambda (in) (-> in {steps})))";

    // Chains of steps made at random, over columns of every kind, including ones of any type and decimals.
    [Theory]
    [MemberData(nameof(Seeds))]
    public void A_random_plan_collects_what_the_same_steps_give(int seed)
    {
        using var data = new Data();
        var random = new Random(seed);
        const string frame = """
            (f/columns :k #("a" "b" "a" "c" nil "b" "a")
                       :n #(1 2 3 nil 5 6 7)
                       :x #(1.5 nil -2.0 0.0 3.5 System.Double:NaN 2.0)
                       :m #(1.00M 2.50M nil 4M 5M 6M 7M)
                       :y #(1 "two" 3 4.5 nil true 7)
                       :b #(true false true nil false true false))
            """;
        for (var round = 0; round < 40; round++)
        {
            // Filters mostly come after other steps, where they can be moved past them.
            var steps = string.Join(' ', Enumerable.Range(0, random.Next(1, 5)).Select(_ => Step(random))
                .Concat(Enumerable.Range(0, random.Next(0, 3)).Select(_ => $"(f/where {Test(random)})")));
            var eager = Outcome(data, $"(-> {frame} {steps.Replace("(f/lazy ", "(identity ")})");
            var written = $"(define plan (-> (f/lazy {frame}) {steps}))";
            if (Outcome(data, $"(do {written} {frame})").StartsWith("error", StringComparison.Ordinal))
            {
                // What the columns alone show to be wrong is said sooner than what a row shows, and so may differ from
                // what the eager steps, which stop at the first error, have to say.
                Assert.True(eager.StartsWith("error", StringComparison.Ordinal), $"{steps}\nlazy fails, eager: {eager}");
                continue;
            }

            var lazy = Outcome(data, $"(-> (f/lazy {frame}) {steps} (f/collect))");
            Assert.True(eager == lazy, $"{steps}\neager: {eager}\nlazy:  {lazy}");
        }
    }

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(1, 60)];

    private static string Pick(Random random, params string[] choices) => choices[random.Next(choices.Length)];

    internal static string Test(Random random)
    {
        var (column, value) = Pick(random, ":k \"a\"", ":k \"b\"", ":n 2", ":n 5", ":n 1.5", ":x 0.0", ":x 2", ":m 2.0M", ":b true",
            ":y 3", ":w 2", ":z 1.0", ":n nil", ":k 1") is var both ? (both[..2], both[3..]) : default;
        return Pick(random, $"(= {column} {value})", $"(/= {column} {value})", $"(not (= {column} {value}))",
            $"(> {column} {value})", $"(<= {column} {value})", $"(= {column} {value})", "(> :n :x)",
            "(and (= :k \"a\") (>= :n 2))", $"(or (nil? {column}) (= {column} {value}))", "(> :n (mean :n))",
            "(> (* :x 2.0) :n)", "(if (= :k \"a\") (> :n 1) false)", "(let (z (* :x :x)) (> z 1.0))");
    }

    internal static string Step(Random random)
    {
        string Of(params string[] choices) => Pick(random, choices);
        var column = Of(":k", ":n", ":x", ":m", ":y", ":b", ":n", ":x", ":k");
        return random.Next(18) switch
        {
            0 or 1 or 2 => $"(f/where {Test(random)})",
            3 or 4 => $"(f/with {Of(":k", ":n", ":x", ":z", ":w", ":z")} {Of("(* :x 2.0)", "(+ :n 1)", "(/ :n 2)", "(* :x :n)", "7", "2.5", "(> :n 2)", "(+ :m :n)", "(str :k)", "(sum :n)", ":y", ":n")})",
            5 or 6 => $"(f/sort-by {Of(":n", ":x", ":k", ":m", ":y", "(desc :n)", "(desc :x)", "(+ :x 1.0)")})",
            7 => $"(f/select {Of(":k :n :x :m :b", ":n :x :y :k", ":x :k :b :m :n", ":k :n :x :m :y :b")})",
            8 => $"(f/drop {Of(":m", ":y", ":b", column)})",
            9 => $"(f/rename {Of(":n :x", ":x :z", ":k :w", ":y :w", ":m :z")})",
            10 => $"(f/{Of("head", "tail")} {random.Next(5)})",
            11 => Of("(f/distinct)", $"(f/distinct {column})", "(f/drop-missing)", $"(f/drop-missing {column})"),
            12 => $"(f/fill-missing {Of(":n 0", ":x 1.0", ":n \"none\"", ":k \"?\"")})",
            13 => $"(f/group-by {Of(":k", ":k :b", ":y")}) (f/agg :n (sum :n) :c (count) :x (max :x))",
            14 or 15 => $"(f/join (f/lazy (f/columns :k #(\"a\" \"b\" \"d\") :w #(1 2 3) :n #(9 8 7))) :on :k :how {Of(":inner", ":left", ":right", ":full", ":semi", ":anti", ":inner")})",
            16 => $"(f/join (f/columns :n #(1 2 5) :z #(9.0 8.0 7.0)) :on :n :how {Of(":inner", ":left", ":full")})",
            _ => Of("(f/append (f/columns :n #(100) :k #(\"z\")))", "(f/agg :c (count) :t (sum :n))",
                "(f/pivot-longer #(:n :x))", "(f/describe)")
        };
    }

    [Fact]
    public void A_scan_reads_nothing_more_than_its_header_until_collected()
    {
        using var data = new Data();
        Assert.Equal("#<plan scan where>", Eval(data, "(f/where (f/scan SALES) (> :units 1))"));
        // A file that is wrong further down is found when it is read.
        Assert.Equal("true", Eval(data, $"""
            (f/write (f/columns :a #(1)) "{data.Path("later.csv")}")
            (define plan (f/scan "{data.Path("later.csv")}"))
            (f/write (f/columns :a #(1 2 3)) "{data.Path("later.csv")}")
            (= 3 (count (f/collect plan)))
            """));
    }

    [Fact]
    public void A_plan_over_JSON_collects_and_says_what_is_wrong_where_it_was_written()
    {
        using var data = new Data();
        Assert.Equal("#(4)", Eval(data, "(f/column (f/collect (f/where (f/scan JSON) (> :units 3))) :units)"));
        var (message, underlined, _) = FrameErrors.Of(data.Program("""
            (define plan (f/where (f/scan JSON) (> :unit 3)))
            (f/collect plan)
            """));
        Assert.StartsWith("f/where: there is no column :unit", message);
        Assert.Equal(":unit", underlined);
    }

    [Theory]
    [InlineData("(f/where plan (> :unit 1))", ":unit", "f/where: there is no column :unit")]
    [InlineData("(f/select plan :product :unit)", ":unit", "f/select: there is no column :unit")]
    [InlineData("(f/with plan :t (* :units :cost))", ":cost", "f/with: there is no column :cost")]
    [InlineData("(f/sort-by plan (desc :cost))", ":cost", "f/sort-by: there is no column :cost")]
    [InlineData("(f/rename plan :cost :price)", ":cost", "f/rename: there is no column :cost")]
    [InlineData("(f/head plan -1)", "-1", "f/head: the number of rows")]
    [InlineData("(f/group-by plan :cost)", ":cost", "f/group-by: there is no column :cost")]
    [InlineData("(f/agg (f/group-by plan :region) :t (sum :cost))", ":cost", "f/agg: there is no column :cost")]
    [InlineData("(f/agg (f/group-by plan :region) :t :units)", ":units", "f/agg: :units has a value in every row")]
    [InlineData("(f/join plan (f/scan PEOPLE) :on :product)", ":product", "f/join: the right frame has no column")]
    [InlineData("(f/where (f/group-by plan :region) (> :units 1))", "(f/group-by plan :region)", "f/where: expected a frame, but was given a grouped frame")]
    [InlineData("(f/pivot-longer plan #(:units :cost))", ":cost", "f/pivot-longer: there is no column :cost")]
    [InlineData("(f/append plan 5)", "5", "f/append: expected a frame")]
    [InlineData("(f/where (f/select plan :product) (> :units 1))", ":units", "f/where: there is no column :units")]
    [InlineData("(f/column plan :units)", "plan", "f/column: expected a frame, but was given a lazy plan")]
    public void A_step_that_the_columns_show_to_be_wrong_fails_where_it_is_written(string step, string under, string says)
    {
        using var data = new Data();
        var (message, underlined, _) = FrameErrors.Of(data.Program($"(define plan (f/scan SALES))\n{step}"));
        Assert.StartsWith(says, message);
        Assert.Equal(under, underlined);
    }

    [Fact]
    public void A_sum_of_a_column_declared_to_be_text_fails_before_the_plan_is_run()
    {
        using var data = new Data();
        var (message, underlined, _) = FrameErrors.Of(data.Program(
            "(f/agg (f/scan SALES :types {:product :string}) :t (sum :product))"));
        Assert.StartsWith("f/agg: sum needs numbers", message);
        Assert.Equal(":product", underlined);
    }

    [Theory]
    [InlineData("(f/sort-by :code)\n  (f/where (> (/ 1 (int :units)) 0))", "(int :units)")]
    [InlineData("(f/group-by :region)\n  (f/agg :x (sum :product))", ":product")]
    [InlineData("(f/where (> :region 1))", ":region")]
    public void A_step_that_fails_on_the_data_fails_where_it_is_written(string step, string under)
    {
        using var data = new Data();
        var (_, underlined, shown) = FrameErrors.Of(data.Program($"(define plan (-> (f/scan SALES)\n  {step}))\n(f/collect plan)"));
        Assert.Equal(under, underlined);
        Assert.DoesNotContain("(f/collect plan)", shown);
    }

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

    [Fact]
    public void A_function_of_the_program_runs_for_the_rows_it_would_have_run_for()
    {
        using var data = new Data();
        Assert.Equal("#(6 6)", Eval(data, """
            (define seen (atom 0))
            (define (note x) (swap! seen inc) x)
            (define eager (-> (f/read SALES) (f/with :u (note :units)) (f/where (= :region "north"))))
            (define after-eager (deref seen))
            (define lazy (-> (f/scan SALES) (f/with :u (note :units)) (f/where (= :region "north")) (f/collect)))
            (vector after-eager (- (deref seen) after-eager))
            """));
    }

    [Fact]
    public void Collect_takes_a_frame_as_it_is_and_a_plan_can_be_collected_twice()
    {
        using var data = new Data();
        Assert.Equal("true", Eval(data, """
            (define plan (f/where (f/scan SALES) (> :units 1)))
            (and (= (f/collect plan) (f/collect plan)) (= (f/collect (f/read SALES)) (f/read SALES)))
            """));
        Assert.Equal("#(true false)", Eval(data, """
            (vector (f/grouped? (f/collect (f/group-by (f/scan SALES) :region))) (f/frame? (f/scan SALES)))
            """));
    }

    [Fact]
    public void Expressions_read_the_variables_as_they_were_at_the_step()
    {
        using var data = new Data();
        Assert.Equal("#(8)", Eval(data, """
            (define plan (f/where (f/scan SALES) (> :units (+ least 4))))
            (define least 100)
            (f/column (f/collect plan) :units)
            """));
    }

    [Fact]
    public void A_plan_of_things_that_never_change_is_immutable()
    {
        using var data = new Data();
        Assert.Equal("#(true true false)", Eval(data, """
            (define d (mutable-dict))
            (vector (immutable? (f/where (f/scan SALES) (> :units (+ least 1))))
                    (immutable? (f/sort-by (f/lazy (f/columns :a #(1))) (desc :a)))
                    (immutable? (f/lazy (f/columns :a (list d)))))
            """));
    }
}
