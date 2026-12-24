using System.Globalization;
using System.Text.RegularExpressions;
using Lispish;
using Data = Lispish.Tests.FrameLazyTests.Data;

namespace Lispish.Tests;

/// <summary>f/sink, which must write what f/write writes of the same steps done to the whole frame.</summary>
[TestClass(DisableParallelization = true)]
public partial class FrameStreamTests
{
    [GeneratedRegex(@" \(lines? [^)]*\)")]
    private static partial Regex Line();

    // What a program leaves in a file, or what its error says, without the line that only f/sink can tell.
    private static string Written(Data data, string program, string file)
    {
        File.Delete(data.Path(file));
        try
        {
            using var evaluator = new Evaluator();
            evaluator.EvalAll(data.Program(program));
            return File.ReadAllText(data.Path(file));
        }
        catch (EvalException error)
        {
            Assert.False(File.Exists(data.Path(file)), "A failed write left a file");
            return "error: " + Line().Replace(error.Detail, "").Replace("f/scan", "f/read");
        }
    }

    private static string Threaded(string steps) => steps.Length == 0 ? "" : $"((lambda (in) (-> in {steps})))";

    private static string Eager(Data data, string steps) => Written(data,
        $"(f/write (->> (f/read SALES) (identity) {Threaded(steps).Replace("f/scan", "f/read")}) \"{data.Path("eager.csv")}\")",
        "eager.csv");

    private static string Sunk(Data data, string steps, int batch) => Written(data,
        $"(f/sink (->> (f/scan SALES) (identity) {Threaded(steps)}) \"{data.Path("sunk.csv")}\" :batch {batch})",
        "sunk.csv");

    [Theory]
    [MemberData(nameof(FrameLazyTests.Pipelines), MemberType = typeof(FrameLazyTests))]
    public void A_sink_writes_what_the_same_steps_give_whatever_the_batch(string steps)
    {
        using var data = new Data();
        var eager = Eager(data, steps);
        foreach (var batch in (int[])[1, 2, 5, 1000])
        {
            var sunk = Sunk(data, steps, batch);
            Assert.True(eager == sunk, $"batch {batch}\neager:\n{eager}\nsunk:\n{sunk}");
        }
    }

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(1, 16)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void A_random_sink_writes_what_the_same_steps_give(int seed)
    {
        using var data = new Data();
        var random = new Random(seed);
        File.WriteAllText(data.Path("mixed.csv"), """
            k,n,x,m,y,b
            a,1,1.5,1.00,1,true
            b,2,,2.50,two,false
            a,3,-2.0,,3,true
            c,,0.0,4,4.5,
            ,5,3.5,5,,false
            b,6,NaN,6,true,true
            a,7,2.0,7,7,false

            """);
        const string types = ":types {:m :decimal}";
        for (var round = 0; round < 15; round++)
        {
            var steps = string.Join(' ', Enumerable.Range(0, random.Next(1, 5)).Select(_ => FrameLazyTests.Step(random))
                .Concat(Enumerable.Range(0, random.Next(0, 3)).Select(_ => $"(f/where {FrameLazyTests.Test(random)})")))
                .Replace("(f/lazy ", "(identity ");
            var batch = random.Next(1, 5);
            var eager = Written(data,
                $"(f/write (-> (f/read \"{data.Path("mixed.csv")}\" {types}) {steps}) \"{data.Path("eager.csv")}\")", "eager.csv");
            var sunk = Written(data,
                $"(f/sink (-> (f/scan \"{data.Path("mixed.csv")}\" {types}) {steps}) \"{data.Path("sunk.csv")}\" :batch {batch})",
                "sunk.csv");
            var collected = Written(data,
                $"(f/write (-> (f/scan \"{data.Path("mixed.csv")}\" {types}) {steps} (f/collect)) \"{data.Path("sunk.csv")}\")",
                "sunk.csv");
            Assert.True(eager == collected || eager.StartsWith("error", StringComparison.Ordinal)
                && collected.StartsWith("error", StringComparison.Ordinal),
                $"{steps}\neager:\n{eager}\ncollected:\n{collected}");
            // What the columns alone show to be wrong is said when a step is written, and may not be what a row shows.
            if (eager.StartsWith("error", StringComparison.Ordinal) && sunk.StartsWith("error", StringComparison.Ordinal))
                continue;
            Assert.True(eager == sunk, $"{steps} :batch {batch}\neager:\n{eager}\nsunk:\n{sunk}");
        }
    }

    [Theory]
    // No rows, and no columns.
    [InlineData("a,b\n", "")]
    [InlineData("", "")]
    [InlineData("a,b\n", "(f/where (> :a 1))")]
    [InlineData("a,b\n", "(f/agg :n (count) :s (sum :a) :m (mean :a))")]
    [InlineData("a,b\n", "(f/group-by :a) (f/agg :n (count) :s (sum :b))")]
    // A column with no values, or none in some batches.
    [InlineData("a,b\n1,\n2,\n", "(f/agg :s (sum :b) :x (max :b) :f (first :b) :n (count :b))")]
    [InlineData("a,b\n,1\n,2\n3,\n,\n", "(f/group-by :a) (f/agg :s (sum :b))")]
    // Text that looks like numbers further down, dates with and without times, and quoted text.
    [InlineData("a,b\n1,2\n2,007\n3,x\n", "(f/where (/= :b \"2\"))")]
    [InlineData("d\n2026-01-02\n2026-01-03\n2026-01-04 10:30\n", "")]
    [InlineData("a,b\n\"x\ny\",\"\"\n\"q\"\"q\", z \n", "")]
    [InlineData("a\n1\n\n3\n", "(f/with :b (* :a 2))")]
    // A made column that is ints in some rows and doubles in others, which nothing reads.
    [InlineData("a\n1\n2\n3\n4\n", "(f/with :b (if (> :a 2) 1.5 0))")]
    [InlineData("a\n1\n2\n3\n4\n", "(f/with :b (if (> :a 2) 0 1.5)) (f/select :b)")]
    [InlineData("a\n1\n2\n3\n4\n", "(f/with :b (if (> :a 2) 1.5 nil))")]
    [InlineData("d,a\n2026-01-02,1\n2026-01-03,2\n", "(f/with :e (if (> :a 1) (System.DateTime. 2026 1 1) :d))")]
    // Sums too large for an int, and sums of doubles added in the order of the rows.
    [InlineData("a\n9223372036854775807\n9223372036854775807\n1\n", "(f/agg :s (sum :a) :m (mean :a))")]
    [InlineData("a\n0.1\n0.2\n0.3\n1e16\n1.0\n-1e16\n", "(f/agg :s (sum :a) :m (mean :a) :md (median :a))")]
    [InlineData("a,b\n1,2\n3,4\n5,6\n", "(f/head 0)")]
    [InlineData("a,b\n1,2\n3,4\n5,6\n", "(f/tail 2) (f/agg :s (sum :a))")]
    [InlineData("a,b\n1,2\n3,4\n1,6\n", "(f/group-by :a) (f/agg :s (/ (sum :b) (count)) :l (let (t (sum :b)) (+ t 1)))")]
    [InlineData("a,b\n1,2\n3,4\n", "(f/agg :v ((lambda (xs) (count xs)) :a))")]
    public void A_sink_of_an_edge_case_is_the_same(string text, string steps)
    {
        using var data = new Data();
        File.WriteAllText(data.Path("edge.csv"), text);
        var eager = Written(data,
            $"(f/write (-> (f/read \"{data.Path("edge.csv")}\") {steps}) \"{data.Path("eager.csv")}\")", "eager.csv");
        foreach (var batch in (int[])[1, 2, 3, 100])
            Assert.Equal(eager, Written(data,
                $"(f/sink (-> (f/scan \"{data.Path("edge.csv")}\") {steps}) \"{data.Path("sunk.csv")}\" :batch {batch})",
                "sunk.csv"));
        Assert.Equal(eager, Written(data,
            $"(f/write (-> (f/scan \"{data.Path("edge.csv")}\") {steps} (f/collect)) \"{data.Path("sunk.csv")}\")", "sunk.csv"));
    }

    // Rows of which the first have no :a, so that a key or a column made of it has no values in its first batches, then
    // what each step makes of the later rows.
    private const string Late = "a,n\n,1\n,2\n,3\n1,4\n2,5\n,6\n1,7\n3,8\n";

    // Streamed, whatever the batch, is what eager gives, which is text that a later step or the writer makes of it.
    private static void SinksAsEager(string text, string steps)
    {
        using var data = new Data();
        File.WriteAllText(data.Path("edge.csv"), text);
        var eager = Written(data,
            $"(f/write (-> (f/read \"{data.Path("edge.csv")}\") {steps}) \"{data.Path("eager.csv")}\")", "eager.csv");
        foreach (var batch in (int[])[1, 2, 3, 100])
        {
            var sunk = Written(data,
                $"(f/sink (-> (f/scan \"{data.Path("edge.csv")}\") {steps}) \"{data.Path("sunk.csv")}\" :batch {batch})",
                "sunk.csv");
            Assert.True(eager == sunk, $"{steps} :batch {batch}\neager:\n{eager}\nsunk:\n{sunk}");
        }
    }

    [Theory]
    // Ints in the first batches and doubles later, or the other way round, read by a later step.
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/with :t ((lambda (v) (str (.GetTypeCode v))) :b))")]
    [InlineData("(f/with :b (if (> :n 4) 0 1.5)) (f/with :t ((lambda (v) (str (.GetTypeCode v))) :b))")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0) :t ((lambda (v) (str (.GetTypeCode v))) :b))")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/where (= (str :b) \"0.0\")) (f/with :t ((lambda (v) (str (.GetTypeCode v))) :b))")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/head 3)")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/tail 7)")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/head 3) (f/with :t ((lambda (v) (str (.GetTypeCode v))) :b))")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/sort-by :b) (f/with :t ((lambda (v) (str (.GetTypeCode v))) :b))")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/agg :s (sum :b) :l (max :b) :f (first :b) :d (n-distinct :b))")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/group-by :b) (f/agg :c (count))")]
    [InlineData("(f/agg :s (sum (if (> :n 4) 1.5 0)) :f (first (if (> :n 4) 1.5 0)))")]
    [InlineData("(f/group-by :a) (f/agg :f (first (if (> :n 4) 1.5 0)) :l (last (if (> :n 4) \"x\" :n)))")]
    // Values that depend on a type that varies, though the column made of them is of one.
    [InlineData("(f/with :t (str (if (> :n 4) 1.5 0)))")]
    [InlineData("(f/where (= (str (if (> :n 4) 1.5 0)) \"0.0\"))")]
    [InlineData("(f/group-by (:k (str (if (> :n 4) 1.5 0)))) (f/agg :c (count))")]
    [InlineData("(f/agg :s (first (str (if (> :n 4) 1.5 0))))")]
    // Arithmetic on a column whose type varies, and on one with no values in the first batches.
    [InlineData("(f/with :b (+ (if (> :n 4) 1.5 :n) 1)) (f/with :t ((lambda (v) (str (.GetTypeCode v))) :b))")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 :a)) (f/with :c (* :b 2)) (f/with :t ((lambda (v) (str (.GetTypeCode v))) :c))")]
    [InlineData("(f/with :b (if (> :n 4) :a nil)) (f/with :c (str :b))")]
    // Missing values filled with another type.
    [InlineData("(f/fill-missing :a 0.5) (f/with :t ((lambda (v) (str (.GetTypeCode v))) :a))")]
    [InlineData("(f/fill-missing :a \"none\")")]
    // Branches of different types that nothing reads.
    [InlineData("(f/with :b (if (> :n 4) \"many\" 0.5))")]
    [InlineData("(f/with :b (if (> :n 4) \"many\" (if (> :n 2) 0.5 1)))")]
    // A function of the program's, whose type is not known before it is run.
    [InlineData("(f/with :b (double :n)) (f/with :c ((lambda (x) (if (> x 4) 1.5 0)) :n)) (f/with :t ((lambda (v) (str (.GetTypeCode v))) :c))")]
    public void A_made_column_of_two_types_is_what_it_is_eagerly(string steps) => SinksAsEager(Late, steps);

    // Columns put into one, of which the first batches have no values of one.
    [Theory]
    [InlineData("(f/pivot-longer #(:n :d)) (f/with :t ((lambda (v) (if (nil? v) \"-\" (str (.GetTypeCode v)))) :value))")]
    [InlineData("(f/pivot-longer #(:n :d) :values-to :v) (f/with :t ((lambda (v) (if (nil? v) \"-\" (str (.GetTypeCode v)))) :v))")]
    [InlineData("(f/pivot-longer #(:n :d))")]
    public void Columns_of_two_types_put_into_one_are_as_they_are_eagerly(string steps) =>
        SinksAsEager("n,d\n1,\n2,\n3,1.5\n", steps);

    // The rows that made a column of doubles are dropped after it is made, or left out of what is written.
    [Theory]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/where (< :n 5))")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 nil)) (f/with :c (if (> :n 4) 0.5 2)) (f/where (< :n 5))")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 :a)) (f/drop-missing :a) (f/where (< :n 5))")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/rename :b :d) (f/where (< :n 5)) (f/select :n :d)")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/head 3)")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/where (< :n 5)) (f/sort-by :n)")]
    [InlineData("(f/with :b (if (> :n 4) 1.5 0)) (f/where (< :n 5)) (f/with :z :n)")]
    [InlineData("(f/with :b (if (> :n 4) (System.DateTime:Parse \"2026-01-01 10:00\") (System.DateOnly:Parse \"2026-01-02\"))) (f/where (< :n 5))")]
    [InlineData("(f/fill-missing :a 0.5) (f/where (> :n 3)) (f/where (< :n 6))")]
    [InlineData("(f/with :a (if (> :n 4) 1.5 :a)) (f/with :a :n) (f/where (< :n 5))")]
    public void A_column_is_written_as_the_type_it_was_made(string steps) => SinksAsEager(Late, steps);

    [Theory]
    [InlineData("(f/with :t (if (> (int :units) 4) 1.5 0))")]
    [InlineData("(f/with :t (if (> (int :units) 4) 1.5 0)) (f/head 9)")]
    public void Batches_of_a_made_column_of_two_types_are_of_one(string steps)
    {
        using var data = new Data();
        var types = Eval(data, $"""
            (define batches (await (ch/into #() (f/batch 1 (-> (f/scan SALES) {steps})))))
            (apply str (map (lambda (b) (str (get (last (f/schema b)) :type))) batches))
            """);
        Assert.Contains("double", types);
        Assert.DoesNotContain("int", types);
    }

    [Theory]
    // A key that has no values in the first batch, and another type later.
    [InlineData("(if (> :n 4) 1.5 :a)")]
    [InlineData("(if (> :n 4) \"x\" :a)")]
    [InlineData("(if (> :n 4) :a nil)")]
    [InlineData("(if (> :n 4) (> :a 1) :a)")]
    // A key that is ints in some batches and doubles in others, whose groups are one where the numbers are equal.
    [InlineData("(if (> :n 4) 1.0 1)")]
    [InlineData("(if (> :n 4) (* :a 1.0) :a)")]
    [InlineData("(if (= :n 5) 1.5 :n)")]
    [InlineData("(if (= :n 5) \"five\" :n)")]
    // No values at all.
    [InlineData("(if (> :n 40) 1 nil)")]
    public void A_computed_key_is_grouped_as_it_is_eagerly(string key)
    {
        SinksAsEager(Late, $"(f/group-by (:k {key})) (f/agg :c (count) :s (sum :n))");
        SinksAsEager(Late, $"(f/group-by :a (:k {key})) (f/agg :c (count))");
        SinksAsEager(Late, $"(f/group-by (:k {key})) (f/agg :c (count)) (f/with :t (str :k))");
    }

    [Fact]
    public void Summaries_of_different_types_do_not_disagree_with_each_other()
    {
        using var data = new Data();
        Assert.Equal("1", Eval(data, $"(f/sink (f/agg (f/scan SALES) :a (sum (* :units 1)) :b (sum (* :units 2.0))) \"{data.Path("out.csv")}\" :batch 1)"));
        Assert.Equal("a,b\n17,34.0\n", File.ReadAllText(data.Path("out.csv")));
    }

    [Fact]
    public void A_sink_leaves_a_file_that_may_not_be_written()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows() && System.Environment.IsPrivilegedProcess, "root may write any file");
        using var data = new Data();
        var path = data.Path("locked.csv");
        File.WriteAllText(path, "kept\n");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<EvalException>(() => Eval(data, $"(f/sink (f/scan SALES) \"{path}\")"));
            Assert.Equal("kept\n", File.ReadAllText(path));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    private static (string Message, string File) Failing(Data data, string source)
    {
        File.WriteAllText(data.Path("out.csv"), "kept\n");
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(
            () => evaluator.EvalAll(data.Program(source.Replace("OUT", $"\"{data.Path("out.csv")}\""))));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(data.Path("out.csv"))!, "*.tmp", new EnumerationOptions
        {
            AttributesToSkip = 0
        }));
        return (error.Detail + "\n" + DiagnosticRenderer.Render(error), File.ReadAllText(data.Path("out.csv")));
    }

    [Theory]
    [InlineData("(f/sink (f/where (f/scan SALES) (> (/ 100 (int :units)) 0)) OUT :batch 4)", "line 3 of")]
    [InlineData("(f/sink (f/with (f/scan SALES) :x (/ 1 (- (int :units) 1))) OUT :batch 2)", "line 7 of")]
    [InlineData("(f/sink (f/scan SALES :types {:product :int}) OUT :batch 2)", "line 2")]
    // Which row a function of the program's fails on is only found by calling it again, so the lines of the batch are said.
    [InlineData("(define (check x) (if (= x \"fig\") (throw (new System.Exception \"no figs\")) x))\n(f/sink (f/with (f/scan SALES) :x (check :product)) OUT :batch 4)", "lines 2 to 5 of")]
    public void A_failed_sink_says_the_line_and_leaves_the_file(string source, string line)
    {
        using var data = new Data();
        var (message, file) = Failing(data, source);
        Assert.Contains(line, message);
        Assert.Equal("kept\n", file);
    }

    [Theory]
    [InlineData("(f/with (f/scan SALES) :x (check (seen :units)))")]
    [InlineData("(f/with (f/scan SALES) :x (seen :units) :y (/ 1 (- (int :x) 1)))")]
    [InlineData("(f/with (f/scan SALES) :x ((lambda (u) (check (seen u))) :units))")]
    [InlineData("(f/where (f/scan SALES) (lambda (row) (check (seen (get row :units)))))")]
    [InlineData("(f/with (f/scan SALES) :x (map (lambda (u) (check (seen u))) (list :units)))")]
    [InlineData("(-> (f/scan SALES) (f/with :x (seen :units)) (f/where (> (/ 1 (- (int :x) 1)) 0)))")]
    [InlineData("(f/agg (f/group-by (f/scan SALES) (:k (check (seen :units)))) :n (count))")]
    public void Finding_the_line_that_failed_does_not_call_the_programs_functions_again(string plan)
    {
        using var data = new Data();
        using var evaluator = new Evaluator();
        evaluator.EvalAll(data.Program("""
            (define asked (atom 0))
            (define (seen x) (swap! asked inc) x)
            (define (check x) (if (= x 1) (throw (new System.Exception "one")) x))
            """));
        Assert.Throws<EvalException>(() => evaluator.EvalAll($"(f/sink {plan.Replace("SALES", $"\"{data.Path("sales.csv")}\"")} \"{data.Path("out.csv")}\" :batch 100)"));
        var rows = File.ReadAllLines(data.Path("sales.csv")).Length - 1;
        Assert.InRange(((IntValue)evaluator.EvalAll("(deref asked)")).Value, 0, rows);
    }

    [Fact]
    public void A_sink_can_write_over_the_file_that_it_reads()
    {
        using var data = new Data();
        Assert.Equal("3", Eval(data, "(f/sink (f/where (f/scan SALES) (= :region \"north\")) SALES :batch 1)"));
        Assert.Equal(4, File.ReadAllLines(data.Path("sales.csv")).Length);
    }

    [Fact]
    public void A_sink_takes_a_frame_too_and_writes_tsv()
    {
        using var data = new Data();
        Eval(data, $"(f/sink (f/columns :a #(1 2) :b #(\"x\" nil)) \"{data.Path("out.tsv")}\")");
        Assert.Equal("a\tb\n1\tx\n2\t\n", File.ReadAllText(data.Path("out.tsv")));
    }

    [Fact]
    public void A_head_stops_reading_once_it_has_its_rows()
    {
        using var data = new Data();
        var made = Eval(data, $$"""
            (define asked (atom 0))
            (define (seen x) (swap! asked inc) x)
            (f/sink (-> (f/scan SALES) (f/where (seen :units)) (f/head 1)) "{{data.Path("out.csv")}}" :batch 2)
            (deref asked)
            """);
        Assert.Equal("2", made);
    }

    [Fact]
    public void A_record_that_is_too_long_is_refused_before_the_file_is_read()
    {
        using var data = new Data();
        File.WriteAllText(data.Path("open.csv"), "a,b\n1,\"" + new string('x', 3_000_000));
        var (message, _, _) = FrameErrors.Of(data.Program($"(f/read \"{data.Path("open.csv")}\")"));
        Assert.StartsWith("f/read: line 2: a quoted field is not closed within the 1000000 characters", message);
        Assert.Equal("#(#(1 2))", Eval(data, "(vector (f/shape (f/parse-csv \"a,b\\n1,2\\n\" :max-record 3)))"));
        (message, _, _) = FrameErrors.Of(data.Program("(f/parse-csv \"a,b\\n1,22\\n\" :max-record 3)"));
        Assert.StartsWith("f/parse-csv: line 2: a record is longer than 3 characters", message);
    }

    [Theory]
    [InlineData(2, "#(#(2 4) #(2 4) #(1 4))")]
    [InlineData(100, "#(#(5 4))")]
    public void Batches_of_a_plan_have_the_number_of_rows_asked_for(int size, string shapes)
    {
        using var data = new Data();
        Assert.Equal(shapes, Eval(data, $"""
            (define plan (-> (f/scan SALES) (f/where (/= :product "fig")) (f/select :region :product :units :price)))
            (define batches (await (ch/into #() (f/batch {size} plan))))
            (apply vector (map f/shape batches))
            """));
    }

    [Fact]
    public void An_error_of_a_plan_comes_out_of_its_channel()
    {
        using var data = new Data();
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(data.Program(
            "(await (f/from-chan (f/batch 2 (f/with (f/scan SALES) :x (/ 1 (- (int :units) 1))))))")));
        Assert.Contains("zero", error.Message);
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
        Assert.Contains(says, FrameLazyTests.Explained(data, plan));
    }

    private static string Eval(Data data, string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(data.Program(source)).ToSyntax();
    }
}
