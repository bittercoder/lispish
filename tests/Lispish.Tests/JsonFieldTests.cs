namespace Lispish.Tests;

/// <summary>Record fields that System.Text.Json reads back by the type they were declared with.</summary>
public class JsonFieldTests
{
    private const string Setup = """
        (defenum color :red :green)
        (defrecord car [(paint :type color)])
        (defrecord point :struct [(x :type Integer)])
        (defunion shape (circle (radius :type Double)) (dot))
        (defunion Tree<A> (leaf) (node (value :type A) (kids :type (List (Tree A)))))
        (defn round-trip [v]
          (System.Text.Json.JsonSerializer:Deserialize
            (System.Text.Json.JsonSerializer:Serialize (cast object v)) (.GetType (cast object v))))
        """;

    private static string Eval(string source, AssemblyLoadContextKind context = AssemblyLoadContextKind.Collectible)
    {
        using var evaluator = new Evaluator { DefaultAssemblyLoadContext = context };
        return evaluator.EvalAll(Setup + source).ToSyntax();
    }

    // A host or an editor has many evaluators in one process, which may each have a union of the same name.
    [Fact]
    public void AnUnknownCase_ListsTheCasesOfTheUnionThatTheCallNames()
    {
        using var other = new Evaluator();
        other.EvalAll("(defunion shape (blob) (blot))");
        var error = Assert.Throws<EvalException>(() => Eval(
            """(System.Text.Json.JsonSerializer:Deserialize<shape> "{\"$type\":\"blob\"}")"""));
        Assert.Equal("The cases of shape are \"circle\" and \"dot\". Write one of them as the value of \"$type\".",
            error.Diagnostic!.Hint);
    }

    // Another program's union, or one that this JSON cannot reach, is nothing to the message.
    [Fact]
    public void AnUnknownCase_OfAnotherLibrarysHierarchy_IsNotCalledOneOfAUnion()
    {
        using var other = new Evaluator();
        other.EvalAll("(defunion shape (blob) (blot))");
        var error = Assert.Throws<EvalException>(() => Eval(
            """(System.Text.Json.JsonSerializer:Deserialize<Lispish.Tests.BarnOwner> "{\"Pet\":{\"$type\":\"cow\"}}")"""));
        Assert.DoesNotContain("union", error.Message);
    }

    [Theory]
    [InlineData("(defrecord drawing [(main :type shape)]) (System.Text.Json.JsonSerializer:Deserialize<drawing> \"{\\\"Main\\\":{\\\"$type\\\":\\\"blob\\\"}}\")")]
    [InlineData("(System.Text.Json.JsonSerializer:Deserialize<System.Collections.Generic.List<shape>> \"[{\\\"$type\\\":\\\"blob\\\"}]\")")]
    [InlineData("(System.Text.Json.JsonSerializer:Deserialize \"{\\\"$type\\\":\\\"blob\\\"}\" (.BaseType (.GetType (cast object (dot)))))")]
    public void AnUnknownCase_InsideWhatTheCallReads_IsSaidToBeNoCaseOfTheUnion(string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Contains("which is no case of the union", error.Message);
    }

    [Theory]
    [InlineData("x", "1")]
    [InlineData("x", "\"a\"")]
    [InlineData("x", "nil")]
    [InlineData("x", "99999999999999999999")]
    [InlineData("(x :type BigInteger)", "99999999999999999999")]
    [InlineData("(x :type (or BigInteger nil))", "nil")]
    [InlineData("(x :type (List Integer))", "(list 1 2)")]
    [InlineData("(x :type (List BigInteger))", "(list 99999999999999999999)")]
    [InlineData("(x :type (List Integer))", "(list 99999999999999999999)")]
    [InlineData("(x :type (Map (String :min-length 1) Integer))", "{\"abc\" 1}")]
    [InlineData("(x :type (Map (or String nil) Integer))", "{\"abc\" 1}")]
    [InlineData("(x :type (Map Ratio Integer))", "{1/2 1}")]
    [InlineData("(x :type (Vector Keyword))", "[:a :b]")]
    [InlineData("(x :type (Set Integer))", "#{1 2}")]
    [InlineData("(x :type (LazySeq Integer))", "(map inc [1 2])")]
    [InlineData("(x :type (Map Keyword (List Integer)))", "{:a (list 1)}")]
    [InlineData("(x :type (Map Integer String))", "{1 \"b\"}")]
    [InlineData("(x :type (Map color Integer))", "{color:Green 2}")]
    [InlineData("(x :type (List color))", "(list color:Green :red)")]
    [InlineData("(x :type (List car))", "(list (car :red))")]
    [InlineData("(x :type (List point))", "(list (point 1))")]
    [InlineData("(x :type (List (or Integer nil)))", "(list 1 nil)")]
    [InlineData("(x :type (or (List Double) nil))", "nil")]
    [InlineData("(x :type (Tuple Integer String))", "[1 \"a\"]")]
    [InlineData("(x :type {:a Integer})", "{:a 1}")]
    [InlineData("(x :type Keyword)", ":a")]
    [InlineData("(x :type Ratio)", "1/3")]
    [InlineData("(x :type shape)", "(circle 1.5)")]
    [InlineData("(x :type (or shape nil))", "(dot)")]
    [InlineData("(x :type (List shape))", "(list (dot) (circle 2.0))")]
    [InlineData("(x :type (Tree Integer))", "(node 1 (list (leaf)))")]
    public void AFieldRoundTrips(string field, string value)
    {
        var source = $"(defrecord r [{field}]) (def v (r {value})) (= v (round-trip v))";
        Assert.Equal("true", Eval(source));
        Assert.Equal("true", Eval(source, AssemblyLoadContextKind.Default));
    }

    [Fact]
    public void AnUntypedFieldReadsJsonsOwnKinds() => Assert.Equal("[1 {\"a\" 2.5} true nil]", Eval("""
        (defrecord r [x])
        (:x (System.Text.Json.JsonSerializer:Deserialize<r> "{\"X\":[1,{\"a\":2.5},true,null]}"))
        """));

    [Theory]
    [InlineData("(car :green)", "car")]
    [InlineData("(circle 1.5)", "shape")]
    public void ARecordsNameIsATypeArgument(string value, string type) => Assert.Equal("true", Eval($"""
        (def v {value})
        (def json (System.Text.Json.JsonSerializer:Serialize<{type}> v))
        (= v (System.Text.Json.JsonSerializer:Deserialize<{type}> json))
        """));

    [Fact]
    public void ARecordsNameIsATypeArgumentOfAType() => Assert.Equal("true", Eval("""
        (def cars (list (car :red)))
        (= cars (map identity (System.Text.Json.JsonSerializer:Deserialize<System.Collections.Generic.List<car>>
                                (System.Text.Json.JsonSerializer:Serialize cars))))
        """));

    [Fact]
    public void JsonOfTheWrongKindSaysWhichField() => Assert.Contains("x is (List Integer), and the JSON gives", Eval("""
        (defrecord r [(x :type (List Integer))])
        (try (System.Text.Json.JsonSerializer:Deserialize<r> "{\"X\":\"a\"}")
          (catch System.Exception e e.Message))
        """));

    [Fact]
    public void ALargeIntegerFieldIsStillWrittenInAList() => Assert.Equal("\"[{\\\"X\\\":99999999999999999999}]\"", Eval("""
        (defrecord r [(x :type Integer)])
        (System.Text.Json.JsonSerializer:Serialize (cast object (list (r 99999999999999999999))))
        """));

    [Fact]
    public void AWrongItemSaysWhichField() => Assert.Contains("x is (List String), and the JSON holds", Eval("""
        (defrecord r [(x :type (List String))])
        (try (System.Text.Json.JsonSerializer:Deserialize<r> "{\"X\":[1]}")
          (catch System.Exception e e.Message))
        """));

    // Its classes are not made yet, so there is nothing to name; asking for them then would not end.
    [Fact]
    public void AUnionsOwnMembersCannotNameItAsATypeArgument() => Assert.Throws<EvalException>(() => Eval("""
        (defunion other (one) (two)
          (:members (method Count [this (xs System.Collections.Generic.List<other>)] Int32 (.Count xs))))
        """));

    [Fact]
    public void AUnionsCaseOnItsOwnRoundTrips() =>
        Assert.Equal("true", Eval("(def v (circle 1.5)) (= v (round-trip v))"));

    [Fact]
    public void AListOfAUnionReadsBackAsAListOfIt() => Assert.Equal("true", Eval("""
        (def v (list (circle 1.0) (dot)))
        (= v (map identity (System.Text.Json.JsonSerializer:Deserialize<System.Collections.Generic.List<shape>>
                             (System.Text.Json.JsonSerializer:Serialize v))))
        """));

    private static string Refusal(string field, string json)
    {
        using var evaluator = new Evaluator();
        var source = $"(defunion shape (dot)) (defrecord r [(x :type {field})]) "
            + $"(System.Text.Json.JsonSerializer:Deserialize<r> \"{{\\\"X\\\":{json}}}\")";
        var thrown = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
        return thrown.Message + " / " + thrown.Diagnostic.Primary?.Text;
    }

    [Theory]
    [InlineData("BigInteger", "\\\"a\\\"")]
    [InlineData("(or BigInteger nil)", "true")]
    public void APlainFieldIsNotCalledAnItem(string field, string json) =>
        Assert.DoesNotContain("an item", Refusal(field, json));

    [Theory]
    [InlineData("shape", "{}", "shape")]
    [InlineData("shape", "5", "shape")]
    [InlineData("Integer", "\\\"a\\\"", "could not be converted to Integer.")]
    [InlineData("(or Integer nil)", "\\\"a\\\"", "could not be converted to Integer.")]
    public void DotNetsMessageNamesTypesAsTheProgramDoes(string field, string json, string part)
    {
        var message = Refusal(field, json);

        // Before .NET 11 the serializer names the record, not the type of the field it could not read.
        Assert.Contains(System.Environment.Version.Major < 11 ? part.Replace("to Integer.", "to r.") : part, message);
        Assert.DoesNotContain("LispishDefined", message);
        Assert.DoesNotContain("_v", message);
        Assert.DoesNotContain("System.Int64", message);
    }
}

[System.Text.Json.Serialization.JsonDerivedType(typeof(Hound), "dog")]
public class Beast;

public class Hound : Beast;

public class BarnOwner
{
    public Beast? Pet { get; set; }
}
