#if NET11_0_OR_GREATER
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public record class Cat(string Name);
public record class Dog(string Name);

// A union written in C# 15, as a program would give one to Lispish.
public union Pet(Cat, Dog);

/// <summary>
/// <c>(defunion Name Type...)</c> makes a .NET 11 union type of existing types, as C# 15's <c>union</c> does, and
/// <c>union-value</c> and <c>typeof</c> are what <c>match</c> is built on.
/// </summary>
public class UnionTypeTests
{
    private const string Cat = "Lispish.Tests.Cat", Dog = "Lispish.Tests.Dog", Pet = "Lispish.Tests.Pet";
    private const string Text = "(defunion IntOrText System.Int64 System.String) ";

    [Theory]
    [InlineData("(.Name (typeof System.String))", "\"String\"")]
    [InlineData("(.Name (typeof string))", "\"String\"")]
    [InlineData("(.Name (typeof long))", "\"Int64\"")]
    [InlineData("(.Name (typeof System.Collections.Generic.List<int>))", "\"List`1\"")]
    public void TypeofGivesTheType(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void TypeofNeedsAKnownType() =>
        Assert.Contains("NoSuchType", Assert.Throws<EvalException>(() => Eval("(typeof NoSuchType)")).Detail);

    [Theory]
    [InlineData("(union-value 7)", "7")]
    [InlineData("(union-value nil)", "nil")]
    [InlineData("(union-value \"a\")", "\"a\"")]
    [InlineData($"(.Name (union-value (new {Pet} (new {Cat} \"Tom\"))))", "\"Tom\"")] // a union made in C#
    [InlineData($"(.Name (union-value (new {Pet} (new {Dog} \"Rex\"))))", "\"Rex\"")]
    public void UnionValueGivesTheContentsOfAUnionAndAnythingElseAsItIs(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void DefunionOverTypesGivesTheUnionsName() =>
        Assert.Equal("IntOrText", Eval("(defunion IntOrText System.Int64 System.String)"));

    [Theory]
    [InlineData("(.Value (new IntOrText \"a\"))", "\"a\"")]
    [InlineData("(.Value (new IntOrText 5))", "5")]
    [InlineData("(union-value (new IntOrText 5))", "5")]
    [InlineData("(nil? (as System.Runtime.CompilerServices.IUnion (new IntOrText 5)))", "false")]
    [InlineData("(count (.GetCustomAttributes (.GetType (new IntOrText 5)) false))", "2")]
    [InlineData("(.StartsWith (.Name (typeof IntOrText)) \"IntOrText\")", "true")]
    public void TheUnionIsADotNetUnionType(string source, string expected) => Assert.Equal(expected, Eval(Text + source));

    [Fact]
    public void ACaseCanBeAnyTypeAndItsValueComesBackAsItWasMade() =>
        Assert.Equal("\"Rex\"", Eval($"(defunion Named {Cat} {Dog}) (.Name (union-value (new Named (new {Dog} \"Rex\"))))"));

    [Fact]
    public void ACSharpCodeCanUseWhatLispishMade()
    {
        using var evaluator = new Evaluator();
        foreach (var form in Parser.ParseAll($"(defunion Named {Cat} {Dog})")) evaluator.Eval(form);
        var type = Evaluator.DefinedAssemblies().SelectMany(a => a.GetTypes()).Last(t => t.Name.StartsWith("Named"));
        var union = Activator.CreateInstance(type, new Dog("Rex"));
        Assert.True(union is System.Runtime.CompilerServices.IUnion { Value: Dog { Name: "Rex" } });
    }

    [Theory]
    [InlineData("(defunion U System.Int64 (b x))", "defunion: cannot mix cases with fields and .NET types")]
    [InlineData("(defunion U System.String System.String)", "defunion: duplicate case type: System.String")]
    [InlineData("(defunion 1 System.String)", "defunion: expected a symbol to name the union, got 1")]
    [InlineData("(defunion U)", "defunion: U needs at least one case")]
    public void DefunionOverTypesChecksWhatItIsGiven(string source, string message) =>
        Assert.Contains(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);

    [Fact]
    public void AnUnknownCaseTypeIsAnError() =>
        Assert.Contains("NoSuchType", Assert.Throws<EvalException>(() => Eval("(defunion U NoSuchType)")).Detail);
}

public class UnionExampleTests
{
    [Fact]
    public void TheExampleProgramRuns()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Lispish.slnx"))) folder = folder.Parent!;
        var source = File.ReadAllText(Path.Combine(folder.FullName, "examples", "unions", "unions.lsp"));
        Assert.Equal("(12 12 \"age 42\" \"x is not a number\" 5 3 \"a whole number\" \"nothing\" \"something else\" \"3 whole\" \"1.5 fractional\" 4 2)",
            Eval(source));
    }
}

/// <summary><c>match</c> over .NET unions, such as C# 15's and those <c>defunion</c> makes of types, and over plain values.</summary>
public class UnionMatchTests
{
    private const string Text = "(defunion IntOrText long string) ";
    private const string Null = "(new IntOrText (cast System.String nil))";

    [Theory]
    [InlineData("(match (new IntOrText 5) (long n) (+ n 1) (string s) (count s))", "6")]
    [InlineData("(match (new IntOrText \"abc\") (long n) (+ n 1) (string s) (count s))", "3")]
    [InlineData("(match (new IntOrText \"abc\") (long n) n :else 0)", "0")]
    [InlineData("(match (new IntOrText 5) (long _) 1 (string _) 2)", "1")]
    [InlineData("(match (new IntOrText 5) (string s) s (long n) n)", "5")] // in any order
    [InlineData("(match (new IntOrText 5) (int n) \"int\" (long n) \"long\" (string s) \"string\")", "\"int\"")] // 5 fits Int32, so the first wins
    public void MatchPicksTheClauseOfTheCaseType(string source, string expected) => Assert.Equal(expected, Eval(Text + source));

    [Theory]
    [InlineData("(match (new Lispish.Tests.Pet (new Lispish.Tests.Dog \"Rex\")) (Lispish.Tests.Cat c) (.Name c) (Lispish.Tests.Dog d) (.Name d))", "\"Rex\"")]
    [InlineData("(match (new Lispish.Tests.Pet (new Lispish.Tests.Cat \"Tom\")) (Lispish.Tests.Cat c) (.Name c) (Lispish.Tests.Dog d) (.Name d))", "\"Tom\"")]
    public void ItWorksOnAUnionMadeInCSharp(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void ACaseThatIsMissingIsAnErrorAndNoClauseRuns() =>
        Assert.Contains("match: not exhaustive, missing String", Assert.Throws<EvalException>(() =>
            Eval(Text + "(match (new IntOrText 5) (long n) n)")).Detail);

    [Fact]
    public void ACaseOfACSharpUnionThatIsMissingIsAnError() =>
        Assert.Contains("match: not exhaustive, missing Dog", Assert.Throws<EvalException>(() =>
            Eval("(match (new Lispish.Tests.Pet (new Lispish.Tests.Cat \"Tom\")) (Lispish.Tests.Cat c) 1)")).Detail);

    [Fact]
    public void ABaseTypeOrInterfaceCoversTheCasesItHolds() =>
        Assert.Equal("3", Eval("(defunion Both int string) (match (new Both (cast System.Int32 3)) (System.IComparable x) x)"));

    [Theory]
    [InlineData("(match " + Null + " (long n) n (string s) 1 nil 2)", "2")]
    [InlineData("(match (new IntOrText 4) (long n) n (string s) 1 nil 2)", "4")]
    public void ANilClauseIsForAUnionThatHoldsNothing(string source, string expected) => Assert.Equal(expected, Eval(Text + source));

    [Fact]
    public void ATypeUnionTakesTheNamesOfAnEarlierUnionOfRecords() =>
        Assert.Equal("1", Eval("(defunion U (long n)) (defunion U long string) (match 5 (long n) 1 :else 0)"));

    [Fact]
    public void ATypeUnionThatIsOnlyExpandedForgetsNoRecords() =>
        Assert.Equal("1", Eval("(defunion U (circle r)) (macroexpand '(defunion U long string)) " +
            "(match (circle 1) (circle n) n :else 0)"));

    [Fact]
    public void ABareNameAmongRecordCasesIsAskedAboutNotTakenForAType() =>
        Assert.Contains("write (dot) for a case with no fields", Assert.Throws<EvalException>(() =>
            Eval("(defunion shape (circle r) dot)")).Detail);

    [Fact]
    public void NothingHeldMatchesNoTypeClause() =>
        Assert.Contains("match: no clause matches", Assert.Throws<EvalException>(() =>
            Eval(Text + "(match " + Null + " (long n) n (string s) 1)")).Detail);

    [Theory]
    [InlineData("(match 5 (long n) (+ n 1) :else 0)", "6")]
    [InlineData("(match \"a\" (long n) 1 (string s) 2)", "2")] // not a union, so nothing is said to be missing
    [InlineData("(match nil (long n) 1 nil 2)", "2")]
    [InlineData("(match 1.5 (long n) 1 :else 9)", "9")]
    [InlineData("(match true (bool b) b :else false)", "true")]
    [InlineData("(match false (bool b) b :else true)", "false")] // false is a value, not nothing
    [InlineData("(match 5 (double d) \"double\" (long n) \"long\")", "\"long\"")] // a type, not what a value converts to
    [InlineData("(match 5 (int n) \"int\" (long n) \"long\")", "\"int\"")]
    [InlineData("(match 3000000000 (int n) \"int\" (long n) \"long\")", "\"long\"")]
    [InlineData("(match 1.5 (double d) \"double\" :else \"other\")", "\"double\"")]
    [InlineData("(match '(1 2) (System.Int32[] a) 1 :else 0)", "0")] // a list is not an array
    public void AnyValueCanBeMatchedByItsType(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void AValueOfNoClauseIsAnError() =>
        Assert.Contains("match: no clause matches 1.5", Assert.Throws<EvalException>(() =>
            Eval("(match 1.5 (long n) 1 (string s) 2)")).Detail);

    [Theory]
    [InlineData("(defunion shape (circle r)) (match (circle 1) (circle r) 1 (long n) 2)",
        "match: long is not a case of shape")]
    [InlineData("(defunion shape (circle r) (rect w h)) (match (circle 1) (circle r) 1 (sqare w) 2 :else 0)",
        "match: sqare is not a case of shape")]
    [InlineData("(match 1 (long) 1 :else 0)", "match: a type pattern is (Type name), got (long)")]
    [InlineData("(match 1 (long a b) 1 :else 0)", "match: a type pattern is (Type name), got (long a b)")]
    [InlineData("(match 1 (long n) 1 (long m) 2 :else 0)", "match: long is matched twice")]
    [InlineData("(match 1 (NoSuchType x) 1 :else 0)", "NoSuchType")]
    public void ChecksTypePatterns(string source, string message) =>
        Assert.Contains(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);
}
#endif
