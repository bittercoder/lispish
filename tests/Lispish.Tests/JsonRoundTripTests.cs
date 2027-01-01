namespace Lispish.Tests;

/// <summary>Records whose fields are of types that a program defined, written and read by System.Text.Json.</summary>
public class JsonRoundTripTests
{
    private const string Types = """
        (import System.Text.Json)
        (defenum color :red :dark-green)
        (defexception Lost [])
        (deftype id :distinct Integer)
        (defrecord car [(paint :type color) (second :type (or color nil)) (name :type (or String nil))])
        (defrecord point :struct [(paint :type color)])
        (defrecord owner [(car :type car) (id :type id) (spare :type (or car nil))])
        """;

    private static string Eval(string source, AssemblyLoadContextKind context)
    {
        using var evaluator = new Evaluator { DefaultAssemblyLoadContext = context };
        return evaluator.EvalAll(Types + source).ToSyntax();
    }

    private const string RoundTrip = """
        (defn round-trip [v]
          (System.Text.Json.JsonSerializer:Deserialize
            (System.Text.Json.JsonSerializer:Serialize (cast object v)) (.GetType (cast object v))))
        """;

    [Theory]
    [InlineData("(car :dark-green :red \"a\")")]
    [InlineData("(car :red nil nil)")]
    [InlineData("(point :dark-green)")]
    [InlineData("(owner (car :red nil nil) (id 3) nil)")]
    public void ARecordRoundTrips(string value)
    {
        var source = $"{RoundTrip} (def v {value}) (= v (round-trip v))";
        Assert.Equal("true", Eval(source, AssemblyLoadContextKind.Collectible));
        Assert.Equal("true", Eval(source, AssemblyLoadContextKind.Default));
    }

    [Fact]
    public void AListOfRecordsRoundTrips() => Assert.Equal("true", Eval("""
        (def cars (list (car :red nil "a") (car :dark-green :red "b")))
        (def back (System.Text.Json.JsonSerializer:Deserialize
                    (System.Text.Json.JsonSerializer:Serialize cars)
                    (.MakeArrayType (.GetType (cast object (first cars))))))
        (= cars (map identity back))
        """, AssemblyLoadContextKind.Collectible));

    [Theory]
    [InlineData("(defunion shape (circle (paint :type color)) (dot)) (System.Text.Json.JsonSerializer:Serialize (cast object (circle :red)))", "\"{\\\"$type\\\":\\\"circle\\\",\\\"Paint\\\":0}\"")]
    [InlineData("(System.Text.Json.JsonSerializer:Serialize {:a (car :red nil nil)})", "\"{\\\"a\\\":{\\\"Paint\\\":0,\\\"Second\\\":null,\\\"Name\\\":null}}\"")]
    [InlineData("(defrecord failed [(why :type (or Lost nil))]) (.Why (failed nil))", "nil")]
    [InlineData("(defclass Box (field Paint color)) (def b (new Box)) (set! (.Paint b) :dark-green) (= (.Paint b) color:DarkGreen)", "true")]
    public void ATypeThatAProgramDefinedCanBeAField(string source, string expected) =>
        Assert.Equal(expected, Eval(source, AssemblyLoadContextKind.Collectible));

    [Fact]
    public void AnEnumStaysLispishsOwn() => Assert.Equal("\":dark-green\"", Eval(
        "(str color:DarkGreen)", AssemblyLoadContextKind.Collectible));

    [Fact]
    public void ALargeNumberInAListIsWrittenInFull() => Assert.Equal("\"[{\\\"X\\\":99999999999999999999}]\"", Eval(
        "(defrecord r [x]) (System.Text.Json.JsonSerializer:Serialize (list (r 99999999999999999999)))",
        AssemblyLoadContextKind.Collectible));

    [Fact]
    public void ACaseThatHoldsALargeNumberStillSaysWhichItIs() => Assert.Equal(
        "\"{\\\"a\\\":{\\\"$type\\\":\\\"big\\\",\\\"N\\\":99999999999999999999}}\"",
        Eval("(defunion size (big (n :type Integer)) (none)) "
             + "(System.Text.Json.JsonSerializer:Serialize {:a (big 99999999999999999999)})",
            AssemblyLoadContextKind.Collectible));

    [Theory]
    [InlineData("System.Guid", "(System.Guid:NewGuid)")]
    [InlineData("System.DateTime", "(System.DateTime:Parse \"2020-01-02T03:04:05\")")]
    public void AMapKeyedByADotNetValueRoundTrips(string type, string key) => Assert.Equal("true", Eval(
        $"{RoundTrip} (defrecord r [(m :type (Map {type} Integer))]) (def v (r {{{key} 1}})) (= v (round-trip v))",
        AssemblyLoadContextKind.Collectible));

    [Fact]
    public void ALargeNumberInARecordThatARecordHoldsIsWrittenInFull() => Assert.Equal(
        "\"{\\\"a\\\":{\\\"I\\\":{\\\"N\\\":99999999999999999999}}}\"",
        Eval("(defrecord inner [(n :type Integer)]) (defrecord outer [(i :type inner)]) "
             + "(System.Text.Json.JsonSerializer:Serialize {:a (outer (inner 99999999999999999999))})",
            AssemblyLoadContextKind.Collectible));

    [Fact]
    public void AFieldCanBeAGenericTypeOfItsOwnRecord() => Assert.Equal("true", Eval(
        "(defrecord node [(kids :type System.Collections.Generic.List<node>)]) "
        + "(def kids (new System.Collections.Generic.List<node>)) (.Add kids (node (new System.Collections.Generic.List<node>))) "
        + "(def v (node kids)) (def back (System.Text.Json.JsonSerializer:Deserialize "
        + "(System.Text.Json.JsonSerializer:Serialize v) (.GetType (cast object v)))) (= 1 (.Count (.Kids back)))",
        AssemblyLoadContextKind.Collectible));

    [Fact]
    public void AKeyThatJsonCannotWriteIsWrittenAsItPrints() => Assert.Equal("\"{\\\"#\\\\u003CSystem.IO.DirectoryInfo\\\\u003E\\\":1}\"", Eval(
        "(System.Text.Json.JsonSerializer:Serialize {(new System.IO.DirectoryInfo \".\") 1})",
        AssemblyLoadContextKind.Collectible));

    [Fact]
    public void ARedefinedExceptionKeepsItsName() => Assert.Equal("\"Gone\"", Eval(
        "(defexception Gone []) (defexception Gone []) (.Name (.GetType (new Gone)))",
        AssemblyLoadContextKind.Collectible));
}
