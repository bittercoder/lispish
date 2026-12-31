namespace Lispish.LanguageServer.Tests;

/// <summary>What is known of the columns of a frame before a program runs.</summary>
public class FrameColumnTests
{
    private const string Uri = "file:///frames.lsp";

    private const string Sales = """
        (require lispish.frames :as f)
        (defrecord Sale [(fruit :type String) (units :type (or Int64 nil)) (price :type Decimal)])
        (def sales (f/columns :fruit ["a" "b"] :units [1 nil] :price [1.5M 2M]))
        (def stock (f/columns :fruit ["a"] :shelf ["x"]))
        (defn takes-string [(s :type String)] s)

        """;

    private static List<(string Message, int Line)> Problems(string code)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, Sales + code);
        var lines = Sales.Count(c => c == '\n');
        return client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (int)d!["severity"]! <= 2)
            .Select(d => ((string)d!["message"]!, (int)d["range"]!["start"]!["line"]! - lines))
            .ToList();
    }

    [Theory]
    [InlineData("(f/select sales :fruit :units)")]
    [InlineData("(def a (f/drop sales :units)) (f/select a :fruit :price)")]
    [InlineData("(def a (f/rename sales :units :qty)) (f/select a :qty)")]
    [InlineData("(def a (f/with sales :total (* :units :price))) (f/sort-by a (desc :total))")]
    [InlineData("(def x 1) (f/where sales (and (> :units x) (= :fruit (lit :a))))")]
    [InlineData("(f/where sales (fn [row] true))")]
    [InlineData("(-> sales (f/group-by :fruit) (f/agg :n (count) :total (sum :units)) (f/select :fruit :n :total))")]
    [InlineData("(def a (f/join sales stock :on :fruit)) (f/select a :fruit :shelf :units)")]
    [InlineData("(def a (f/append sales stock)) (f/select a :shelf :units)")]
    [InlineData("(def a (f/pivot-longer sales [:units :price])) (f/select a :fruit :name :value)")]
    [InlineData("(def a (f/pivot-wider sales :names-from :fruit :values-from :units)) (f/select a :price :anything)")]
    [InlineData("(def c :fruit) (f/select (f/select sales c) :whatever)")]
    [InlineData("(def a (f/from [{:x 1} {:x 2 :y \"b\"}])) (f/select a :x :y)")]
    [InlineData("(def a (f/from [(Sale \"a\" 1 2M)])) (f/select a :fruit :price)")]
    [InlineData("(def a (f/rows [:x :y] [[1 2]])) (f/select a :y)")]
    [InlineData("(def a (f/read \"x.csv\")) (f/select a :anything)")]
    [InlineData("(def a (f/read \"x.csv\" :types {:units :int})) (f/select a :anything)")]
    [InlineData("(def a (expect (Frame Sale) (f/read \"x.csv\"))) (f/where a (> :units 1))")]
    [InlineData("(defn g [(df :type (Frame (open {:units Int64})))] (f/select df :units :other))")]
    [InlineData("(def a (f/collect (f/select (f/lazy sales) :fruit))) (f/select a :fruit)")]
    [InlineData("(f/bar sales :x :fruit :y :units)")]
    [InlineData("(def a (f/with sales :name (or :fruit \"none\"))) (f/where a (= :name \"apple\"))")]
    [InlineData("(f/where sales (= :fruit (max :fruit)))")]
    [InlineData("(defn g [(rows :type (Seq {:name String}))] (f/select (f/from rows) :age))")]
    [InlineData("(defn g [(p :type Plan)] p) (g (-> (f/lazy sales) (f/group-by :fruit) (f/agg :n (count))))")]
    [InlineData("(defn g [(p :type Plan)] p) (g (f/join sales (f/lazy stock) :on :fruit))")]
    [InlineData("(def a (f/fill-missing sales :units \"n/a\")) (f/where a (= :units \"n/a\"))")]
    [InlineData("(def c :units) (defn g [(df :type (Frame {:fruit String :price Decimal}))] df) (g (f/drop sales c))")]
    public void WhatFitsHasNoProblem(string code) => Assert.Empty(Problems(code));

    [Theory]
    [InlineData("(f/select sales :fruti)", "there is no column :fruti; the columns are :fruit :units :price")]
    [InlineData("(f/where sales (> :unit 0))", "there is no column :unit;")]
    [InlineData("(f/with sales :t (* :units :prices))", "there is no column :prices;")]
    [InlineData("(f/where sales (> :fruit 0))", ":fruit is a String")]
    [InlineData("(f/with sales :t (+ :fruit 1))", ":fruit is a String")]
    [InlineData("(f/where sales (+ :units 1))", "the test must be Boolean")]
    [InlineData("(f/sort-by sales (desc :nope))", "there is no column :nope;")]
    [InlineData("(def a (f/select sales :fruit)) (f/select a :units)", "there is no column :units;")]
    [InlineData("(def a (f/drop sales :units)) (f/where a (> :units 0))", "there is no column :units;")]
    [InlineData("(def a (f/rename sales :units :qty)) (f/select a :units)", "there is no column :units;")]
    [InlineData("(-> sales (f/group-by :fruit) (f/agg :n (count)) (f/select :price))", "there is no column :price;")]
    [InlineData("(f/group-by sales :nope)", "there is no column :nope;")]
    [InlineData("(f/agg sales :t (sum :nope))", "there is no column :nope;")]
    [InlineData("(def a (f/join sales stock :on :fruit :how :semi)) (f/select a :shelf)", "there is no column :shelf;")]
    [InlineData("(def a (f/pivot-longer sales [:units :price])) (f/select a :units)", "there is no column :units;")]
    [InlineData("(def a (f/from [{:x 1}])) (f/select a :y)", "there is no column :y;")]
    [InlineData("(def a (expect (Frame Sale) (f/read \"x.csv\"))) (f/select a :shelf)", "there is no column :shelf;")]
    [InlineData("(defn g [(df :type (Frame {:units Int64}))] (f/select df :other))", "there is no column :other;")]
    [InlineData("(f/bar sales :x :fruit :y :unit)", "there is no column :unit;")]
    [InlineData("(takes-string (f/cell sales 0 :price))", "Give s a value")]
    [InlineData("(f/where sales (> :units (mean :untis)))", "there is no column :untis;")]
    public void WhatDoesNotFitIsReported(string code, string message)
    {
        var found = Problems(code);
        Assert.True(found.Count == 1 && found[0].Message.Contains(message), $"{code}: {string.Join(" | ", found)}");
    }

    [Fact]
    public void A_frame_that_lacks_a_column_of_a_parameter_is_reported() =>
        Assert.Contains("Give df a value",
            Assert.Single(Problems("(defn g [(df :type (Frame (open {:region String})))] df) (g sales)")).Message);
}
