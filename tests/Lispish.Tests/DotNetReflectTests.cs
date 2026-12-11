using Lispish;

namespace Lispish.Tests;

public class DotNetReflectTests
{
    private const string Sample = "Lispish.Tests.ReflectSample";

    private static SExprBase Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result;
    }

    private static string[] Members(string source) => [.. ((List)Eval(source)).Select(m => m.ToSyntax())];

    [Fact]
    public void ListsPublicStaticMembersFieldsAndPropertiesFirst() => Assert.Equal(
        [
            "#<field Count System.Int32>",
            "#<property Name System.String>",
            "#<method (Make) System.Collections.Generic.List<System.String>>",
            "#<method (Parse System.Int32) System.Void>",
            "#<method (Parse System.String System.Int32&) System.Boolean>"
        ],
        Members($"(reflect {Sample})"));

    [Fact]
    public void CanListInstanceMembers()
    {
        var members = Members($"(reflect {Sample} :instance)");
        Assert.Contains("#<instance property Size System.Int32>", members);
        Assert.Contains("#<instance method (Grow System.Int32[]) System.Void>", members);
        Assert.DoesNotContain("#<field Count System.Int32>", members);
    }

    [Fact]
    public void CanListAllMembers()
    {
        var members = Members($"(reflect {Sample} :all)");
        Assert.Contains("#<instance property Size System.Int32>", members);
        Assert.Contains("#<field Count System.Int32>", members);
    }

    [Theory]
    [InlineData("(dotnet-member-name m)", "Parse")]
    [InlineData("(dotnet-member-kind m)", ":method")]
    [InlineData("(dotnet-member-static m)", "true")]
    [InlineData("(dotnet-member-params m)", "((value System.Int32))")]
    [InlineData("(dotnet-member-returns m)", "System.Void")]
    [InlineData("(dotnet-member? m)", "true")]
    public void MembersAreRecords(string source, string expected) => Assert.Equal(
        expected,
        Eval($"""
            (define m (first (filter (lambda (m) (= (dotnet-member-name m) 'Parse)) (reflect {Sample}))))
            {source}
            """).ToSyntax());

    [Theory]
    [InlineData("(reflect No.Such)", "Unknown .NET type: No.Such")]
    [InlineData("(reflect)", "reflect expects (reflect type) or (reflect type :static|:instance|:all)")]
    [InlineData("(reflect \"System.Math\")", "reflect expects (reflect type) or (reflect type :static|:instance|:all)")]
    [InlineData("(reflect System.Math :some)", "reflect expects (reflect type) or (reflect type :static|:instance|:all)")]
    public void Errors(string source, string message)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }
}

public class ReflectSample
{
    public static int Count = 0;
    public static string Name => "";
    public static void Parse(int value) { }
    public static bool Parse(string text, out int value) => int.TryParse(text, out value);
    public static List<string> Make() => [];
    public int Size => 0;
    public void Grow(params int[] by) { }
}

public class DotNetReflectReplTests
{
    private static string Run(string input)
    {
        var output = new StringWriter { NewLine = "\n" };
        Repl.Run(new StringReader(input), output);
        return output.ToString();
    }

    [Fact]
    public void TheReplShowsOneMemberPerLine() => Assert.Contains(
        "(#<field Count System.Int32>\n #<property Name System.String>\n #<method (Make) ",
        Run("(reflect Lispish.Tests.ReflectSample)\n"));

    [Fact]
    public void OtherListsStayOnOneLine() => Assert.Contains("(1 2)\n", Run("'(1 2)\n"));
}
