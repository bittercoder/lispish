using Lispish;

namespace Lispish.Tests;

public class DotNetImportTests
{
    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    private const string Day = "(import System.DayOfWeek :as Day) ";
    private const string List = "(import System.Collections.Generic.List<> :as List) ";

    [Theory]
    [InlineData("(import System.DayOfWeek :as Day)", "Day")]
    [InlineData(Day + "Day:Friday", "#<System.DayOfWeek>")]
    [InlineData(Day + "(System.Enum:TryParse<Day> \"Friday\")", "(true #<System.DayOfWeek>)")]
    [InlineData("(import System.Text.StringBuilder :as Builder) (.ToString (new Builder \"a\"))", "\"a\"")]
    [InlineData(List + "(new List<System.Int32>)", "#<System.Collections.Generic.List<System.Int32>>")]
    [InlineData(List + Day + "(new List<List<Day>>)",
        "#<System.Collections.Generic.List<System.Collections.Generic.List<System.DayOfWeek>>>")]
    [InlineData(Day + "(import Day :as D) D:Friday", "#<System.DayOfWeek>")]
    [InlineData("(import System.Console :as C) (set! C:Title \"x\") 1", "1")]
    [InlineData("(import System.Math :as M) (M:Max 1 2)", "2")]
    [InlineData("(import System.Math :as M) (first (reflect M :match \"Tau\"))", "#<field Tau System.Double>")]
    [InlineData("(define (f) (import System.Math :as M) (M:Abs -1)) (f)", "1")]
    [InlineData(Day + "(names :type-alias)", "(#<type-alias Day>)")]
    public void Imports(string source, string expected)
    {
        if (source.Contains("Title") && !OperatingSystem.IsWindows()) return; // only Windows lets a title be set
        Assert.Equal(expected, Eval(source));
    }

    [Theory]
    [InlineData("import expects (import Type :as Name)", "(import System.Math)")]
    [InlineData("import expects (import Type :as Name)", "(import System.Math :as a.b)")]
    [InlineData("Unknown .NET type: No.Such", "(import No.Such :as N)")]
    [InlineData("Unknown .NET type: M", "(define (f) (import System.Math :as M) 1) (f) M:PI")]
    public void Errors(string message, string source) => Fails(message, source);

    [Fact]
    public void MembersOfAnAliasAreCompleted()
    {
        var evaluator = new Evaluator();
        evaluator.Eval(Parser.ParseAll("(import System.Math :as M)")[0]);
        Assert.Equal(["Sqrt"], new Completer(evaluator).Complete("(M:Sq", 5).Items);
    }
}
