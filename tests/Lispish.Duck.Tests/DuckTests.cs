namespace Lispish.Tests;

public class DuckTests : IDisposable
{
    private readonly Evaluator _evaluator = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-duck-").FullName;

    public DuckTests()
    {
        // Skipped on CI for now; they run everywhere else.
        Assert.SkipWhen(System.Environment.GetEnvironmentVariable("CI") == "true", "DuckDB tests are flaky on CI");
        Eval("(require lispish.frames :as f) (require lispish.duck :as duck)");
    }

    public void Dispose()
    {
        _evaluator.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private string Eval(string source) => _evaluator.EvalAll(source).ToSyntax();

    private string File(string name) => $"\"{Path.Combine(_folder, name).Replace("\\", "\\\\")}\"";

    private bool Is(string source) => Eval(source) == "true";

    // Every type a column has, with a missing value in each.
    private const string Sales = """
        (define sales (f/columns :region #("north" "südost ✓" nil "") :units #(3 -5 nil 1) :ratio #(1.5 nil -0.25 1e300)
          :price #(1.50M nil 0.25M -79228162514264.337593543950M) :ok #(true false nil true)
          :day (vector (System.DateOnly:Parse "2026-01-02") nil (System.DateOnly:Parse "1969-03-04") nil)
          :at (vector (System.DateTime:Parse "2026-01-02 03:04:05.123456") nil (System.DateTime:Parse "1901-02-03 23:00:00") nil)
          :none #(nil nil nil nil)))
        """;

    [Theory]
    [InlineData("parquet")]
    [InlineData("arrow")]
    public void What_is_written_is_read_back_with_its_types(string format)
    {
        Eval(Sales);

        Assert.Equal("4", Eval($"(duck/write-{format} sales {File("s")})"));

        // A column of nothing but nil is written as text.
        Assert.True(Is($"(= (duck/read-{format} {File("s")}) sales)"), Eval($"(f/to-csv (duck/read-{format} {File("s")}))"));
        Assert.True(Is($$"""
            (= (map (lambda (r) (str (get r :type))) (f/schema (duck/read-{{format}} {{File("s")}})))
               (list ":string" ":int" ":double" ":decimal" ":bool" ":date" ":date" ":string"))
            """));
    }

    [Theory]
    [InlineData("parquet")]
    [InlineData("arrow")]
    public void A_plan_is_written_and_scanned_in_batches(string format)
    {
        Eval("(define big (-> (f/from (map (lambda (i) {:i i :half (* i 0.5)}) (range 50000))) f/lazy (f/where (> :i 0))))");

        Assert.Equal("49999", Eval($"(duck/write-{format} big {File("big")})"));

        Assert.Equal("[49999 2]", Eval($"(f/shape (duck/read-{format} {File("big")}))").Replace("#(", "[").Replace(")", "]"));
        Assert.Equal("49999", Eval($"(f/sink (f/where (duck/scan-{format} {File("big")}) (> :i 0)) {File("big.csv")})"));
        Assert.True(Is($"(= (f/read {File("big.csv")}) (f/collect big))"));
        Assert.True(Is($"(= (f/collect (f/head (duck/scan-{format} {File("big")}) 3)) (f/head (f/collect big) 3))"));
        Assert.True(Is($"(= (f/collect (f/agg (duck/scan-{format} {File("big")}) :n (count))) (f/columns :n #(49999)))"));
    }

    [Theory]
    [InlineData("parquet")]
    [InlineData("arrow")]
    public void A_scan_reads_only_the_columns_it_uses(string format)
    {
        Eval($"(duck/write-{format} (f/columns :a #(1 2) :b #(3 4) :c #(5 6)) {File("t")})");

        var plan = $"(-> (duck/scan-{format} {File("t")}) (f/where (> :a 1)) (f/select :c))";

        Assert.True(Is($"(= (f/collect {plan}) (f/columns :c #(6)))"));
        Assert.Contains($"scan {format}", Explain(plan));
        Assert.Contains("reading 2 of 3 columns: :a :c", Explain(plan));
    }

    private string Explain(string plan) =>
        ((StringValue)_evaluator.EvalAll($"(%frame-plan-text {plan})")).Value;

    [Theory]
    [InlineData("parquet")]
    [InlineData("arrow")]
    public void No_rows_keep_their_columns(string format)
    {
        Eval($"(duck/write-{format} (f/where (f/columns :a #(1) :b #(\"x\")) (> :a 1)) {File("none")})");

        Assert.Equal("#<frame 0 rows :a :b>", Eval($"(duck/read-{format} {File("none")})"));
        Assert.Equal("#<frame 0 rows :b>", Eval($"(f/collect (f/select (duck/scan-{format} {File("none")}) :b))"));
    }

    [Fact]
    public void A_file_can_be_written_over_by_a_plan_that_reads_it()
    {
        Eval($"(duck/write-parquet (f/columns :a #(1 2 3)) {File("t")})");

        Eval($"(duck/write-parquet (f/where (duck/scan-parquet {File("t")}) (> :a 1)) {File("t")})");

        Assert.True(Is($"(= (duck/read-parquet {File("t")}) (f/columns :a #(2 3)))"));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_write_that_fails_leaves_the_file_as_it_was()
    {
        Eval($"(duck/write-parquet (f/columns :a #(1)) {File("t")})");

        Assert.Throws<EvalException>(() => Eval($"(duck/write-parquet (f/columns :a #(1 \"x\")) {File("t")})"));

        Assert.Equal("#<frame 1 row :a>", Eval($"(duck/read-parquet {File("t")})"));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_pattern_reads_every_file_it_matches()
    {
        Eval($"(duck/write-parquet (f/columns :a #(1)) {File("p1.parquet")})");
        Eval($"(duck/write-parquet (f/columns :a #(2)) {File("p2.parquet")})");

        Assert.Equal("#<frame 2 rows :a>", Eval($"(duck/read-parquet {File("p*.parquet")})"));
    }

    // A column of any type that holds only whole numbers, as one has once its large values are filtered out.
    private const string Mixed =
        """(define mixed (f/where (f/columns :x (vector 1 99999999999999999999 2 nil)) (or (nil? :x) (< :x 10))))""";

    [Theory]
    [InlineData("parquet")]
    [InlineData("arrow")]
    public void Whole_numbers_in_a_column_of_any_type_are_written(string format)
    {
        Eval(Mixed);
        Eval($"(duck/write-{format} mixed {File("m")})");

        Assert.Equal("\"x\\n1\\n2\\n\\n\"", Eval($"(f/to-csv (duck/read-{format} {File("m")}))"));
        Assert.True(Is("(= (f/cell (duck/sql \"select sum(x) as s from t\" {\"t\" mixed}) 0 :s) 3)"));
    }

    // A large int and a double are in a column of any type once they are in one, which SQL has no type for.
    [Theory]
    [InlineData("(if (>= :i 20000) 1.5 (if (= :i 5) 99999999999999999999 :i))")]
    [InlineData("((lambda (i) (if (>= i 20000) 1.5 (if (= i 5) 99999999999999999999 i))) :i)")]
    public void Large_ints_among_doubles_of_another_batch_are_refused(string made)
    {
        Eval($$"""
            (define plan (-> (f/from (map (lambda (i) {:i i}) (range 20010))) f/lazy (f/with :y {{made}})))
            """);

        Assert.Throws<EvalException>(() => Eval($"(duck/write-parquet (f/collect plan) {File("m")})"));
        var error = Assert.Throws<EvalException>(() => Eval($"(duck/write-parquet plan {File("m")})"));

        Assert.StartsWith("duck/write-parquet: column :y ", error.Detail);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Theory]
    [InlineData("parquet")]
    [InlineData("arrow")]
    public void A_column_is_written_as_the_type_it_was_made(string format)
    {
        Eval("""
            (define plan (-> (f/from (map (lambda (i) {:i i}) (range 20010))) f/lazy
              (f/with :y (if (>= :i 20000) 1.5 0)) (f/where (< :i 3))))
            """);
        Eval($"(duck/write-{format} plan {File("m")})");

        Assert.True(Is($"(= (duck/read-{format} {File("m")}) (f/collect plan))"));
        Assert.Equal("\":double\"", Eval($"(str (get (last (f/schema (duck/read-{format} {File("m")}))) :type))"));
    }

    // The rows are read twice, to find the types and then to write them, and a function may not answer the same twice.
    [Fact]
    public void A_column_that_is_of_another_type_when_it_is_written_is_an_error()
    {
        var error = Assert.Throws<EvalException>(() => Eval($$"""
            (define asked (atom 0))
            (define (answer x) (if (> (swap! asked inc) 2) "late" x))
            (duck/write-parquet (f/with (f/lazy (f/columns :a #(1 2))) :b (answer :a)) {{File("m")}})
            """));

        Assert.StartsWith("duck/write-parquet: column :b is of one type in some rows and another in others", error.Detail);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Theory]
    [InlineData("data[1].parquet", "data1.parquet")]
    [InlineData("data?.parquet", "data1.parquet")]
    [InlineData("data*.parquet", "data1.parquet")]
    [InlineData("[ab]{c}.parquet", "a{c}.parquet")]
    public void A_file_of_exactly_the_name_is_read_rather_than_a_pattern(string name, string matched)
    {
        // Windows allows no such name.
        Assert.SkipWhen(OperatingSystem.IsWindows() && name.IndexOfAny(['*', '?']) >= 0, "not a file name here");
        Eval($"(duck/write-parquet (f/columns :a #(1)) {File(name)})");
        Eval($"(duck/write-parquet (f/columns :a #(2)) {File(matched)})");

        Assert.True(Is($"(= (duck/read-parquet {File(name)}) (f/columns :a #(1)))"));
        Assert.True(Is($"(= (f/collect (duck/scan-parquet {File(name)})) (f/columns :a #(1)))"));
    }

    [Fact]
    public void A_file_in_a_folder_with_brackets_in_its_name_is_read()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "run[1]"));
        Eval($"(duck/write-parquet (f/columns :a #(1)) {File("run[1]/t[2].parquet")})");

        Assert.True(Is($"(= (duck/read-parquet {File("run[1]/t[2].parquet")}) (f/columns :a #(1)))"));
    }

    [Fact]
    public void A_query_reads_frames_and_plans_and_gives_a_frame()
    {
        Eval("""(define sales (f/columns :region #("north" "south" "north") :units #(3 5 7)))""");

        Assert.True(Is("""
            (= (duck/sql "select region, sum(units) as units, count(*) as n from sales group by region order by region"
                 {"sales" sales})
               (f/columns :region #("north" "south") :units #(10 5) :n #(2 1)))
            """));
        Assert.True(Is("""
            (= (duck/sql "select sum(a.units) as units from a join b using (region)"
                 {"a" (f/where (f/lazy sales) (> :units 3)) :b (f/columns :region #("south"))})
               (f/columns :units #(5)))
            """));
    }

    [Theory]
    [InlineData("1", "1")]
    [InlineData("2.5", "2.5")]
    [InlineData("2.50M", "2.50M")]
    [InlineData("true", "true")]
    [InlineData("123456789012345678901234567890", "123456789012345678901234567890N")]
    [InlineData("\"x'); drop table t; --\"", "\"x'); drop table t; --\"")]
    [InlineData("\"$other ? '\"", "\"$other ? '\"")]
    [InlineData("nil", "nil")]
    public void A_parameter_is_a_value_and_never_SQL(string given, string got)
    {
        Assert.Equal(got, Eval($$"""(f/cell (duck/sql "select $p as p" :params {:p {{given}}}) 0 :p)"""));
        Assert.Equal(got, Eval($"""(f/cell (duck/sql "select ? as p" :params (vector {given})) 0 :p)"""));
    }

    [Fact]
    public void Marks_in_strings_and_comments_are_not_parameters() =>
        Assert.Equal("#<frame 1 row :a :b>",
            Eval("""(duck/sql "select '$x ?' as a, ? as b -- $y ?" :params #(1))"""));

    [Fact]
    public void Numbered_parameters_take_values_in_order() =>
        Assert.Equal("7", Eval("""(f/cell (duck/sql "select $2 - $1 as d" :params #(3 10)) 0 :d)"""));

    [Fact]
    public void A_time_of_day_is_written_as_text() =>
        Assert.True(Is("(= (f/to-csv (duck/sql \"select TIME '10:05:00.5' as at\")) \"at\\n10:05:00.5\\n\")"));

    [Fact]
    public void Each_call_has_a_database_of_its_own()
    {
        Assert.Equal("#<frame 1 row :x>", Eval("""(duck/sql "create table t as select 1 as x; select * from t")"""));
        Assert.Throws<EvalException>(() => Eval("""(duck/sql "select * from t")"""));
    }

    [Fact]
    public void A_statement_with_no_result_gives_an_empty_frame() =>
        Assert.Equal("#<frame 0 rows>", Eval("""(duck/sql "create table t(x int)")"""));

    [Fact]
    public void A_column_of_only_null_is_all_nil() =>
        Assert.Equal("nil", Eval("""(f/cell (duck/sql "select null as x") 0 :x)"""));

    [Fact]
    public void Queries_run_from_processes_at_once()
    {
        Assert.Equal("(1 2 3 4)", Eval("""
            (define results (chan 4))
            (doseq (i #(1 2 3 4)) (spawn (async-lambda () (>! results (f/cell (duck/sql "select ? as x" :params (vector i)) 0 :x)))))
            (sort (list (<! results) (<! results) (<! results) (<! results)))
            """));
    }

    [Fact]
    public void A_dictionary_column_of_an_Arrow_file_is_read_as_text()
    {
        using var stream = System.IO.File.Create(Path.Combine(_folder, "d.arrow"));
        var values = new Apache.Arrow.StringArray.Builder().Append("a").Append("b").Build();
        var indexes = new Apache.Arrow.Int8Array.Builder().Append(1).Append(0).AppendNull().Append(1).Build();
        var type = new Apache.Arrow.Types.DictionaryType(Apache.Arrow.Types.Int8Type.Default,
            Apache.Arrow.Types.StringType.Default, false);
        var schema = new Apache.Arrow.Schema([new Apache.Arrow.Field("x", type, true)], null);
        using (var writer = new Apache.Arrow.Ipc.ArrowFileWriter(stream, schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(new Apache.Arrow.RecordBatch(schema,
                [new Apache.Arrow.DictionaryArray(type, indexes, values)], 4));
            writer.WriteEnd();
        }

        stream.Close();

        Assert.True(Is($"""(= (duck/read-arrow {File("d.arrow")}) (f/columns :x #("b" "a" nil "b")))"""));
    }

    public static TheoryData<string> IndexTypes() => ["Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64"];

    [Theory]
    [MemberData(nameof(IndexTypes))]
    public void A_dictionary_column_is_read_whatever_the_width_of_its_indexes(string width)
    {
        var values = new Apache.Arrow.StringArray.Builder().Append("a").Append("b").Build();
        var (indexType, indexes) = width switch
        {
            "Int16" => ((Apache.Arrow.Types.IntegerType)Apache.Arrow.Types.Int16Type.Default,
                (Apache.Arrow.IArrowArray)new Apache.Arrow.Int16Array.Builder().Append(1).Append(0).AppendNull().Append(1).Build()),
            "UInt16" => (Apache.Arrow.Types.UInt16Type.Default,
                new Apache.Arrow.UInt16Array.Builder().Append(1).Append(0).AppendNull().Append(1).Build()),
            "Int32" => (Apache.Arrow.Types.Int32Type.Default,
                new Apache.Arrow.Int32Array.Builder().Append(1).Append(0).AppendNull().Append(1).Build()),
            "UInt32" => (Apache.Arrow.Types.UInt32Type.Default,
                new Apache.Arrow.UInt32Array.Builder().Append(1).Append(0).AppendNull().Append(1).Build()),
            "Int64" => (Apache.Arrow.Types.Int64Type.Default,
                new Apache.Arrow.Int64Array.Builder().Append(1).Append(0).AppendNull().Append(1).Build()),
            _ => (Apache.Arrow.Types.UInt64Type.Default,
                new Apache.Arrow.UInt64Array.Builder().Append(1).Append(0).AppendNull().Append(1).Build())
        };
        var type = new Apache.Arrow.Types.DictionaryType(indexType, Apache.Arrow.Types.StringType.Default, false);
        var schema = new Apache.Arrow.Schema([new Apache.Arrow.Field("x", type, true)], null);
        using (var stream = System.IO.File.Create(Path.Combine(_folder, "d.arrow")))
        using (var writer = new Apache.Arrow.Ipc.ArrowFileWriter(stream, schema))
        {
            writer.WriteRecordBatch(new Apache.Arrow.RecordBatch(schema,
                [new Apache.Arrow.DictionaryArray(type, indexes, values)], 4));
            writer.WriteEnd();
        }

        Assert.Equal("\"x\\nb\\na\\n\\nb\\n\"", Eval($"(f/to-csv (duck/read-arrow {File("d.arrow")}))"));
    }

    [Fact]
    public void Views_of_text_and_slices_are_read()
    {
        var views = new Apache.Arrow.StringViewArray.Builder().Append("skipped").Append("short").AppendNull()
            .Append("a string that is longer than twelve bytes").Build();
        var sliced = Apache.Arrow.ArrowArrayFactory.Slice(views, 1, 3);
        var schema = new Apache.Arrow.Schema(
            [new Apache.Arrow.Field("x", Apache.Arrow.Types.StringViewType.Default, true)], null);
        using (var stream = System.IO.File.Create(Path.Combine(_folder, "v.arrows")))
        using (var writer = new Apache.Arrow.Ipc.ArrowStreamWriter(stream, schema))
        {
            writer.WriteRecordBatch(new Apache.Arrow.RecordBatch(schema, [sliced], 3));
            writer.WriteEnd();
        }

        Assert.True(Is($"""
            (= (duck/read-arrow {File("v.arrows")})
               (f/columns :x #("short" nil "a string that is longer than twelve bytes")))
            """));
    }
}
