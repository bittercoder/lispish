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
}
