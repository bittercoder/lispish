namespace Lispish.Tests;

/// <summary>The types of frames that say their columns, as they are read and as a run checks them.</summary>
public class FrameTypeTests
{
    private const string Sales = "(require lispish.frames :as f) (def sales (f/columns :fruit [\"a\" \"b\"] :units [1 nil] :price [1.5M 2M])) ";

    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code) => Assert.Throws<EvalException>(() => Run(code)).Detail;

    [Theory]
    [InlineData("(Frame {:fruit String :sold (or Int64 nil)})")]
    [InlineData("(Frame (open {:units Int64}))")]
    [InlineData("(Plan {:units Int64})")]
    [InlineData("(Frame {\"Unit Price\" Decimal})")]
    public void A_frame_type_is_read_as_written(string written) =>
        Assert.Equal(written, TypeSyntax.Read(Parser.ParseAll(written)[0]).ToString());

    [Theory]
    [InlineData("(expect (Frame {:fruit String :units (or Int64 nil) :price Decimal}) sales)")]
    [InlineData("(expect (Frame (open {:fruit String})) sales)")]
    [InlineData("(expect (Frame {:fruit Any :units (or Number nil) :price Number}) sales)")]
    [InlineData("(expect Frame sales)")]
    [InlineData("(expect (Plan {:fruit String}) (f/lazy sales))")]
    [InlineData("(defrecord Sale [(fruit :type String) (units :type (or Int64 nil)) (price :type Decimal)]) (expect (Frame Sale) sales)")]
    public void A_frame_with_those_columns_is_taken(string code) => Run(Sales + code);

    [Theory]
    [InlineData("(expect (Frame (open {:region String})) sales)",
        "expect: the value has no column :region; its columns are :fruit :units :price")]
    [InlineData("(expect (Frame {:fruit String}) sales)",
        "expect: the value has a column :units, which its type does not")]
    [InlineData("(expect (Frame (open {:fruit Int64})) sales)",
        "expect: column :fruit of the value must be Int64, but is string")]
    [InlineData("(expect (Frame (open {:units Int64})) sales)",
        "expect: column :units of the value must have no missing values, but row 2 has none")]
    [InlineData("(defn f [(df :type (Frame (open {:units String})))] df) (f sales)",
        "f: column :units of df must be String, but is int")]
    [InlineData("(defrecord Sale [(fruit :type String)]) (expect (Frame Sale) sales)",
        "expect: the value has a column :units, which its type does not")]
    public void An_error_names_the_column_that_does_not_fit(string code, string message) =>
        Assert.Equal(message, Fails(Sales + code));

    [Fact]
    public void The_row_and_the_item_are_both_named() => Assert.Equal(
        "expect: column :n of item 2 of the value must have no missing values, but row 1 has none",
        Fails("(require lispish.frames :as f) (expect (List (Frame {:n Int64})) (list (f/columns :n [1]) (f/columns :n [nil])))"));

    private const string Stock = "(def stock (f/columns :fruit [\"a\" \"c\"] :units [5 6] :shelf [\"x\" \"y\"])) ";

    // What is worked out before running has to be what a run makes.
    [Theory]
    [InlineData("sales")]
    [InlineData("(f/select sales :price :fruit)")]
    [InlineData("(f/drop sales :units)")]
    [InlineData("(f/rename sales :units :qty)")]
    [InlineData("(f/with sales :total (* :units :price) :half (/ :units 2) :big (> :price 1M) :more (+ :units 1.5))")]
    [InlineData("(f/drop-missing sales)")]
    [InlineData("(f/fill-missing sales :units 0)")]
    [InlineData("(f/append sales stock)")]
    [InlineData("(f/join sales stock :on :fruit)")]
    [InlineData("(f/join sales stock :on :fruit :how :left)")]
    [InlineData("(f/join sales stock :on :fruit :how :full)")]
    [InlineData("(f/join sales stock :on :fruit :how :anti)")]
    [InlineData("(f/pivot-longer sales [:units :price])")]
    [InlineData("(f/agg sales :n (count) :d (n-distinct :fruit) :u (sum :units) :m (mean :units) :p (median :price) :x (max :fruit))")]
    [InlineData("(f/agg (f/group-by sales :fruit (:cheap (< :price 2M))) :n (count) :u (min :units))")]
    [InlineData("(f/from [{:x 1} {:x 2 :y \"b\"}])")]
    [InlineData("(f/rows [:x :y] [[1 2.5] [nil 3]])")]
    public void The_columns_that_are_worked_out_are_those_that_are_made(string code)
    {
        using var evaluator = new Evaluator();
        var made = Assert.IsType<FrameValue>(evaluator.EvalAll(Sales + Stock + code));
        var program = Sales + Stock + "\n(def result " + code + ")\nresult";
        var found = Lispish.LanguageServer.Server.ForCheck(() => new Evaluator()).TypeAt(program, program.Length - 6);
        var columns = Assert.IsType<ShapeType>(FrameSchema.Of(found?.Type));

        Assert.Equal(made.Columns.Select(c => c.Name), columns.Entries.Select(e => e.Key));
        // Each column that a run makes is of what was said of it.
        Assert.Null(FrameSchema.Find(made, columns, found!.Type, null));
    }
}
