using System.Text.Json;

namespace Lispish.Tests;

/// <summary>What System.Text.Json writes for Lispish's values: the data, and none of the interpreter's own fields.</summary>
public class JsonTests
{
    private static string Json(string source, string before = "")
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(import System.Text.Json) " + before);
        return Assert.IsType<StringValue>(evaluator.EvalAll($"(System.Text.Json.JsonSerializer:Serialize {source})")).Value;
    }

    [Theory]
    [InlineData("(list 1 2)", "[1,2]")]
    [InlineData("'()", "[]")]
    [InlineData("[1 \"a\" true nil]", "[1,\"a\",true,null]")]
    [InlineData("(list :a 'b \\c)", "[\"a\",\"b\",\"c\"]")]
    [InlineData("{:a (list {\"c\" 2.5})}", "{\"a\":[{\"c\":2.5}]}")]
    [InlineData("#{1}", "[1]")]
    [InlineData("(map inc (list 1 2))", "[2,3]")]
    [InlineData("(list 100000000000000000000 1/2 1.5M)", "[100000000000000000000,\"1/2\",1.5]")]
    [InlineData("(let [d (mutable-dict)] (put! d :k (list 1)) d)", "{\"k\":[1]}")]
    public void DataIsWrittenAsData(string source, string expected) => Assert.Equal(expected, Json(source));

    [Fact]
    public void ARecordIsWrittenAsCSharpWritesIt() =>
        Assert.Equal("{\"X\":1,\"Next\":{\"X\":2,\"Next\":null}}", Json("(P 1 (P 2 nil))", "(defrecord P [x next])"));

    [Fact]
    public void EveryKindOfValueSaysHowItIsWritten()
    {
        Type[] all = [.. typeof(SExprBase).Assembly.GetTypes(), .. typeof(Evaluator).Assembly.GetTypes()];
        var missing = all
            .Where(t => !t.IsAbstract && typeof(SExprBase).IsAssignableFrom(t))
            .Where(t => !t.IsDefined(typeof(System.Text.Json.Serialization.JsonConverterAttribute), false))
            .Select(t => t.Name);
        Assert.Empty(missing);
    }
}
