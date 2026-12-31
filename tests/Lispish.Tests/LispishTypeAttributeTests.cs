using System.Runtime.CompilerServices;

namespace Lispish.Tests;

/// <summary>The declaration that a type made by Lispish, or written in C#, carries in its attribute.</summary>
[Collection(RunsAloneCollection.Name)]
public class LispishTypeAttributeTests
{
    private const string Money = "(deftype Money (Integer :min 0))";

    [Theory]
    [InlineData("(defunion Tree<A> (leaf) (node (left :type (Tree A)) (v :type A) (right :type (Tree A))))", "Tree", "(.BaseType (.GetType (leaf)))")]
    [InlineData("(defunion shape (circle (r :type Double)) (square (side :type (Number :min 0 :max 10))))", "shape", "(.BaseType (.GetType (circle 1.0)))")]
    [InlineData("(defunion wrapped (wrapped v))", "wrapped", "(.GetType (wrapped 1))")]
    [InlineData("(defrecord Order [(id :type Integer) (note :type (or String nil)) (at :type System.Uri) extra])", "Order", "(.GetType (Order 1 nil (new System.Uri \"http://a/\") 2))")]
    [InlineData(Money + " (defrecord Price [(amount :type Money) (all :type (List Money)) (by :type (Map Keyword Money))])", "Price", "(.GetType (Price 1 (list 2) {:k 3}))")]
    [InlineData("(defrecord Kinds [(a :type (one-of :x :y)) (b :type {:id Integer :n (Optional String)}) (c :type (Tuple Integer String)) "
        + "(d :type (fn [Integer] String)) (e :type (where Integer even? \"an even number\")) (f :type (where Integer (fn [x] true) \"any\"))])", "Kinds", "(.GetType (Kinds :x {:id 1} [1 \"a\"] str 2 3))")]
    [InlineData("(defrecord Inner [(v :type Integer)]) (defunion Outer (one (i :type Inner)) (two (all :type (List Inner))))", "Outer", "(.BaseType (.GetType (one (Inner 1))))")]
    [InlineData("(defunion L (end) (more (next :type L))) (defunion Holds<A> (holds (a :type A) (l :type L))) (defrecord Uses [(h :type (Holds Integer)) (c :type more)])", "Uses", "(.GetType (Uses (holds 1 (end)) (more (end))))")]
    [InlineData("(deftype Meters :distinct Double)", "Meters", "(.GetType (Meters 1.0))")]
    [InlineData("(deftype Code String) (defrecord R [(c :type (Code :min-length 2))])", "R", "(.GetType (R \"ab\"))")]
    [InlineData("(defrecord R [(xs :type (List String :min-length 1)) (m :type (Map Keyword Integer :max-length 3))])", "R",
        "(.GetType (R (list \"a\") {}))")]
    [InlineData("(defrecord R [(df :type (or nil (Frame {\"unit price\" Int64}))) (o :type (or nil (Frame (open {:units Int64}))))])", "R",
        "(.GetType (R nil nil))")]
    [InlineData("(defrecord R [(n :type Number)])", "R", "(.GetType (R 1))")]
    [InlineData("(defunion Tree (leaf) (node (kids :type (List Forest)))) (defunion Forest (trees (first :type Tree)))", "Forest",
        "(.BaseType (.GetType (trees (leaf))))")]
#if NET11_0_OR_GREATER
    [InlineData("(defunion either System.String System.Int32)", "either", "(typeof either)")]
#endif
    public void AnotherEvaluatorReadsAnEqualDeclaration(string code, string name, string classOf)
    {
        using var one = new Evaluator();
        var type = (Type)((DotNetObject)one.EvalAll($"{code} {classOf}")).Value!;
        var written = one.DeclarationNamed(name);
        Assert.NotNull(written);

        using var other = new Evaluator();
        other.TypeWarning = message => Assert.Fail(message);
        var read = other.DeclarationOf(type);

        Assert.Equal(written.ToString(), read?.ToString());
    }

    [Fact]
    public void ADeclarationThatIsReferredToIsLinked()
    {
        using var one = new Evaluator();
        var type = (Type)((DotNetObject)one.EvalAll(
            "(defrecord Inner [(v :type Integer)]) (defrecord Outer [(i :type Inner)]) (.GetType (Outer (Inner 1)))")).Value!;
        using var other = new Evaluator();

        var field = other.DeclarationOf(type)!.Cases[0].Fields[0];

        Assert.Equal("v", field.Type.Declared?.Definition.Cases[0].Fields[0].Name);
    }

    [Theory]
    [InlineData("(defrecord Node [(next :type (or Node nil))]) (.GetType (Node nil))")]
    [InlineData("(defunion Node (Node (next :type (or Node nil)))) (.GetType (Node nil))")]
    public void ADeclarationThatNamesItselfIsLinked(string code)
    {
        using var one = new Evaluator();
        var type = (Type)((DotNetObject)one.EvalAll(code)).Value!;
        using var other = new Evaluator();

        var field = (UnionType)other.DeclarationOf(type)!.Cases[0].Fields[0].Type;

        Assert.NotNull(field.Choices[0].Declared);
        var (member, _) = TypeSchema.OfMember(type.GetProperty("Next")!, typeof(object));
        Assert.Equal("(or Node nil)", member.ToString());
    }

    [Fact]
    public void BoundsAndNumbersAreKeptOnWhatHasThem()
    {
        using var evaluator = new Evaluator();
        var type = (Type)((DotNetObject)evaluator.EvalAll(
            "(defrecord R [(xs :type (List String :min-length 1)) (n :type Number)]) (.GetType (R (list \"a\") 1))")).Value!;
        using var other = new Evaluator();

        var bounded = Assert.IsType<BoundedType>(other.DeclarationOf(type)!.Cases[0].Fields[0].Type);
        Assert.Equal("min-length", Assert.Single(bounded.Bounds).Name);
        var property = type.GetProperty("N")!;
        Assert.Equal("Number", TypeSchema.OfMember(property, property.PropertyType).Type.ToString());
    }

    [LispishType(1, "(record \"demo\" \"Odd\" (\"x\" %foo))")]
    private sealed class Odd;

    [Fact]
    public void ACaseSaysWhatItsUnionDeclares()
    {
        using var evaluator = new Evaluator();
        var type = (Type)((DotNetObject)evaluator.EvalAll("(defunion shape (circle r) (square side)) (.GetType (circle 1))")).Value!;

        Assert.Equal("shape", evaluator.DeclarationOf(type)?.Name);
    }

    [Fact]
    public void AFieldThatItsCarrierSaysLessThanHasItsTypeOnTheParameterAndTheProperty()
    {
        using var evaluator = new Evaluator();
        var type = (Type)((DotNetObject)evaluator.EvalAll(
            "(defrecord Order [(id :type (Integer :min 1)) (at :type System.Uri)]) (.GetType (Order 1 (new System.Uri \"http://a/\")))")).Value!;
        var property = type.GetProperty("Id")!;
        var parameter = type.GetConstructors().Single(c => c.GetParameters().Length == 2).GetParameters()[0];

        Assert.Equal("(Integer :min 1)", TypeSchema.OfMember(property, property.PropertyType).Type.ToString());
        Assert.Equal("(Integer :min 1)", TypeSchema.OfMember(parameter, parameter.ParameterType).Type.ToString());
    }

    [LispishType(1, "record \"demo\"")]
    private sealed class Broken;

    [LispishType(99, "(record \"demo\" \"Later\")")]
    private sealed class Later;

    [LispishType(1, "(record \"demo\" \"Point\" (\"x\" (Integer :min 0)) (\"tag\" (%net \"System.Uri\" 0)) (\"other\" (%ref 1 \"Pair\")))",
        typeof(Uri), typeof(Pair))]
    private sealed class Point;

    [LispishType(1, "(sum \"demo\" \"Pair\" [\"A\"] (\"pair\" (\"a\" A) (\"rest\" (%ref -1 \"Pair\" A))) (\"none\"))")]
    private abstract class Pair;

    private sealed class Member
    {
        [LispishType(99, "Integer")]
        public long Newer { get; set; }
    }

    [Fact]
    public void AClassOfCSharpsIsBelieved()
    {
        using var evaluator = new Evaluator();

        var read = evaluator.DeclarationOf(typeof(Point));

        Assert.Equal("(record demo/Point (Point (x (Integer :min 0)) (tag System.Uri) (other Pair)))", read?.ToString());
    }

    [Theory]
    [InlineData(typeof(Broken), "has a broken schema")]
    [InlineData(typeof(Later), "is of version 99")]
    [InlineData(typeof(Odd), "has a broken schema")]
    public void WhatCannotBeReadIsTheDotNetTypeAndIsSaidOnce(Type type, string said)
    {
        using var evaluator = new Evaluator();
        var told = new List<string>();
        evaluator.TypeWarning = told.Add;

        Assert.Null(evaluator.DeclarationOf(type));
        Assert.Null(evaluator.DeclarationOf(type));
        Assert.Contains(said, Assert.Single(told));
    }

    [Fact]
    public void AMemberOfAnUnknownVersionIsItsCarrier()
    {
        var property = typeof(Member).GetProperty(nameof(Member.Newer))!;

        var (type, problem) = TypeSchema.OfMember(property, property.PropertyType);

        Assert.Equal("System.Int64", type.ToString());
        Assert.Contains("version 99", problem);
    }

    [Fact]
    public void ReadingADeclarationDoesNotKeepADisposedEvaluatorsTypes()
    {
        var type = ReadAndDispose();
        for (var i = 0; i < 10 && type.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(type.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ReadAndDispose()
    {
        using var one = new Evaluator();
        var type = (Type)((DotNetObject)one.EvalAll(
            "(defunion L (end) (more (next :type L) (v :type (Integer :min 0)))) (defrecord Uses [(l :type L)]) (.GetType (Uses (end)))")).Value!;
        using var other = new Evaluator();
        Assert.Equal("Uses", other.DeclarationOf(type)?.Name);
        return new WeakReference(type);
    }
}
