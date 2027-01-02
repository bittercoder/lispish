namespace Lispish.Tests;

public class SizedIntegerDotNetTests
{
    private static string Run(string program) => new Evaluator().EvalAll(program).ToSyntax();

    [Theory]
    [InlineData("(str (.GetType (System.Math:Abs (cast Int32 -3))))", "\"System.Int64\"")]
    [InlineData("(.Length (System.BitConverter:GetBytes (cast Int32 1)))", "4")]
    [InlineData("(.Length (System.BitConverter:GetBytes (cast Int16 1)))", "2")]
    [InlineData("(.Length (System.BitConverter:GetBytes 1))", "8")]
    [InlineData("(def (n :type Int32) 1) (str (.GetType (System.Linq.Enumerable:ToArray (System.Linq.Enumerable:Repeat n 1))))", "\"System.Int32[]\"")]
    public void AMethodIsGivenTheSizedType(string program, string expected) => Assert.Equal(expected, Run(program));

    [Theory]
    [InlineData("(def (n :type Int32) 7) (type-of (first (System.Linq.Enumerable:Repeat n 1)))", "Integer")]
    [InlineData("(def (n :type Int32) 7) (System.String:Format \"{0}\" n)", "\"7\"")]
    [InlineData("(def (n :type Int32) 7) (def s (new System.Collections.Generic.HashSet<System.Object>)) (.Add s n) (.Contains s 7)", "true")]
    [InlineData("(def (n :type Int32) 7) (.CompareTo 7 n)", "0")]
    [InlineData("(def (n :type Int32) 7) (System.Math:Max n 9000000000)", "9000000000")]
    public void ASizeChangesNothingElse(string program, string expected) => Assert.Equal(expected, Run(program));

    [Theory]
    [InlineData("(def (n :type Int32) 1) (str (.GetType (System.Collections.Immutable.ImmutableList:Create n 9000000000)))", "System.Int64")]
    [InlineData("(def (a :type Int16) 1) (def (b :type Int32) 2) (str (.GetType (System.Collections.Immutable.ImmutableList:Create a b)))", "System.Int64")]
    [InlineData("(def (a :type Int32) 1) (str (.GetType (System.Collections.Immutable.ImmutableList:Create a a)))", "System.Int32")]
    public void TwoIntegersOfOneTypeParameterAgree(string program, string item) => Assert.Contains($"[{item}]", Run(program));

    public static class Overloads
    {
        public static string F(uint x) => "uint";
        public static string F(long x) => "long";
    }

    [Fact]
    public void ASizeWidensBeforeItNarrows() => Assert.Equal("\"long\"", Run(
        "(def (n :type Int32) 5) (Lispish.Tests.SizedIntegerDotNetTests+Overloads:F n)"));

    [Fact]
    public void ASizedAndAPlainIntegerChooseApart() => Assert.Equal("(8 4 8 4)", Run(
        "(defn n [x] (.Length (System.BitConverter:GetBytes x))) (list (n 1) (n (cast Int32 1)) (n 1) (n (cast Int32 1)))"));

    [Fact]
    public void ARecordReadFromJsonHasASizedField() => Assert.Equal("Int32", Run(
        "(defrecord R [(x :type Int32)]) (type-of (:x (System.Text.Json.JsonSerializer:Deserialize<R> \"{\\\"X\\\": 5}\")))"));
}
