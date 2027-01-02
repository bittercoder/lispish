using System.Collections;
using Lispish;

namespace Lispish.Tests;

/// <summary>The class that mutable-dict makes: a .NET Dictionary whose every write goes through one place.</summary>
public class MutableDictionaryTests
{
    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(str (mutable-dict (String Integer) (\"a\" 1)))", "\"#<Dictionary {\\\"a\\\" 1}>\"")]
    [InlineData("(type-of (mutable-dict (\"a\" 1)))", "System.Collections.Generic.Dictionary<System.String,System.Int64>")]
    [InlineData("(let [d (mutable-dict (\"a\" 1))] (.Add d \"b\" 2) (.TryAdd d \"c\" 3) (set! (.Item d \"a\") 4) (+ (get d \"a\") (.Item d \"b\") (.Count d)))", "9")]
    [InlineData("(matches? System.Collections.Generic.Dictionary<String,Int64> (mutable-dict (\"a\" 1)))", "true")]
    public void ItBehavesAsADictionary(string source, string expected) => Assert.Equal(expected, Run(source));

    [Fact]
    public void ADebuggerCanReadWhatItHolds() =>
        Assert.True(DotNetCollections.ReadRunsNoCode(new MutableDictionary<string, int>()));

    [Fact]
    public void EveryWriteIsAdmitted()
    {
        var held = new MutableDictionary<string, int> { Admits = (key, value) => (key.ToUpperInvariant(), value + 1) };
        held.Add("a", 0);
        held.TryAdd("b", 0);
        held["c"] = 0;
        ((IDictionary<string, int>)held).Add("d", 0);
        ((ICollection<KeyValuePair<string, int>>)held).Add(new("e", 0));
        ((IDictionary)held).Add("f", 0);
        ((IDictionary)held)["g"] = 0;
        ((IDictionary<string, int>)held)["h"] = 0;

        Assert.Equal(["A", "B", "C", "D", "E", "F", "G", "H"], held.Keys);
        Assert.All(held.Values, value => Assert.Equal(1, value));
    }
}
