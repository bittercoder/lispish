namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public class TypeQueryTests
{
    private static string Run(string program)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(program)!.ToSyntax();
    }

    private static string Doc(string program, string name) =>
        Run($"{program}\n(doc-string '{name})");

    [Fact]
    public void A_record_is_described_with_its_fields_and_doc()
    {
        var said = Doc("(defrecord Order \"An order.\" [(id :type Integer) total])", "Order");

        Assert.Contains("(Order id total)", said);
        Assert.Contains("the fields id Integer and total.", said);
        Assert.Contains("An order.", said);
    }

    [Fact]
    public void A_record_with_no_doc_string_says_what_its_constructor_makes() =>
        Assert.Contains("Makes an Order record from its fields.",
            Run("(defrecord Order [id])\n(get (first (signature Order)) :doc)"));

    [Theory]
    [InlineData("(defenum Color \"Colours.\" :red (:green \"Go\"))", "Color", "Values: :red, :green (Go).")]
    [InlineData("(defunion Shape (circle radius) (square side))", "Shape", "Cases: (circle radius), (square side).")]
    [InlineData("(deftype Port \"A port.\" (Integer :min 1))", "Port", "(Integer :min 1)")]
    [InlineData("(defmeta owner \"Who.\" [(team :type String)] :on #{:function})", "owner", "metadata key (owner (team String))")]
    [InlineData("", "since", "metadata key (since (version String))")]
    [InlineData("", "Integer", "built-in type Integer")]
    [InlineData("", "System.Text.StringBuilder", "class System.Text.StringBuilder")]
    [InlineData("", "System.Math:Abs", "(System.Math:Abs (value System.Int32)) -> System.Int32")]
    public void Types_keys_and_methods_are_described(string program, string name, string expected) =>
        Assert.Contains(expected, Doc(program, name));

    [Fact]
    public void A_type_that_types_gave_is_described_and_has_its_values()
    {
        const string program = "(defenum Color :red)\n(def found (first (types :enum)))\n";

        Assert.Contains("enum Color", Run(program + "(doc-string found)"));
        Assert.Contains("enum Color", Run(program + "(doc-string (first (types :enum)))"));
        Assert.Equal("([:red nil])", Run(program + "(values-of (first (types :enum)))"));
        Assert.Equal("([:red nil])", Run(program + "(values-of found)"));
    }

    [Fact]
    public void A_definition_read_from_a_file_says_where_it_is()
    {
        using var folder = new ScriptFolder();
        var file = folder.Write("main.lsp", "(defn area \"Area.\" [x] x)\n(if (.Contains (doc-string 'area) \"main.lsp:1:\") nil (throw (new System.Exception \"no place\")))");

        Assert.Equal(0, folder.Run(file).Code);
    }

    [Fact]
    public void A_record_constructor_has_field_types_and_a_result()
    {
        const string program = "(defrecord Order [(id :type Integer)])\n(def way (first (signature Order)))\n";

        Assert.Equal("\"Order\"", Run(program + "(:result way)"));
        Assert.Equal("\"Integer\"", Run(program + "(:type (first (:parameters way)))"));
    }

    [Fact]
    public void A_dotnet_method_has_a_signature() =>
        Assert.Equal("true", Run("(some? (first (signature System.Math:Abs)))"));

    [Fact]
    public void An_imported_type_can_name_a_method() =>
        Assert.Equal("\"Math:Abs\"", Run("(import System.Math)\n(:name (first (signature Math:Abs)))"));

    private const string Shop = """
        (defrecord Order [(id :type Integer) total])
        (defrecord Note [text])
        (deftype Line {:total Decimal})
        (defunion Shape (circle radius) (square side))
        (defn total-of [(o :type Order)] (:total o))
        (defn maybe [(o :type (or Order nil))] o)
        (defn anything [(o :type Any)] o)
        (defn latest [] :returns Order (Order 1 2))
        (defn show-all [(os :type (List Order))] os)
        """;

    [Theory]
    [InlineData("(types :with :total)", "Line Order")]
    [InlineData("(types :with :radius)", "Shape circle")]
    [InlineData("(types :alias)", "Flow Line")]
    public void Types_are_filtered(string query, string expected) =>
        Assert.Equal(expected, Run($"{Shop}\n(join \" \" (map (fn [t] (str (:name t))) {query}))").Trim('"'));

    [Theory]
    [InlineData("(types System :class :implementing System.IDisposable :match \"ConsoleKey\")", "0")]
    [InlineData("(types System.IO :class :implementing System.IDisposable :match \"StreamReader\")", "1")]
    [InlineData("(types System :enum :match \"DayOfWeek\")", "1")]
    [InlineData("(types System :struct :with :ticks :match \"DateTime\")", "2")]
    public void Dotnet_types_are_filtered(string query, string count) =>
        Assert.Equal(count, Run($"(count {query})"));

    [Theory]
    [InlineData("(names :function :accepting Order)", "total-of maybe")]
    [InlineData("(names :function :returning Order)", "Order latest")]
    [InlineData("(names :accepting (List Order))", "show-all")]
    public void Names_are_found_by_type(string query, string expected)
    {
        var found = Run($"{Shop}\n(join \" \" (map (fn [n] (str (:name n))) {query}))").Trim('"').Split(' ');

        foreach (var name in expected.Split(' ')) Assert.Contains(name, found);
        Assert.DoesNotContain("anything", found);
    }

    [Theory]
    [InlineData("(doc ", "Order")]
    [InlineData("(doc Col", "Color")]
    [InlineData("(doc own", "owner")]
    [InlineData("(signature tota", "total-of")]
    [InlineData("(effect-of tota", "total-of")]
    [InlineData("(meta Ord", "Order")]
    [InlineData("(meta-of total-of ", "owner")]
    [InlineData("(names :meta own", "owner")]
    [InlineData("(unknowns ", "shop")]
    [InlineData("(strict-check sh", "shop")]
    public void Names_keys_and_modules_are_offered(string typed, string expected)
    {
        const string program = """
            (module shop (export save))
            (defrecord Order [total])
            (defenum Color :red)
            (defmeta owner [(team :type String)] :on #{:function})
            (defn total-of [o] o)

            """;
        using var evaluator = new Evaluator();
        var text = program + typed;

        Assert.Contains(expected, new Completer(evaluator).Complete(text, text.Length).Items);
    }

    [Fact]
    public void A_modules_types_are_filtered_and_described()
    {
        using var folder = new ScriptFolder();
        folder.Write("shop.lsp", "(module shop (export Order))\n(defrecord Order [total])");
        var file = folder.Write("main.lsp", """
            (require "shop.lsp")
            (defn check [ok] (if ok nil (throw (new System.Exception "no"))))
            (check (= (count (types shop :with :total)) 1))
            (check (.Contains (doc-string (first (types shop))) "A record"))
            """);

        var run = folder.Run(file);

        Assert.True(run.Code == 0, run.Errors);
    }

    [Theory]
    [InlineData("(defn having [f] (types :with f))\n(count (having :total))", "1")]
    [InlineData("(defrecord point [x])\n(defn point \"Makes a pair.\" [a] a)\n(.Contains (doc-string 'point) \"Makes a pair.\")", "true")]
    [InlineData("(import System.Math)\n(doc-string 'Math:PI)", "\"field Math:PI System.Double\"")]
    public void What_is_asked_about_is_followed(string program, string expected)
    {
        var order = program.Contains("having") ? "(defrecord Order [total])\n" : "";

        Assert.Equal(expected, Run(order + program));
    }

    [Fact]
    public void A_union_is_listed_as_implementing_what_its_members_do() =>
        Assert.Equal("1", Run("""
            (defunion Shape (circle r) (square s)
              (:members (:implements System.IDisposable (Dispose [this] nil))))
            (count (types :union :implementing System.IDisposable))
            """));
}
