namespace Lispish.Tests;

/// <summary>A binding vector is taken wherever the list it stands for is.</summary>
public sealed class VectorReviewTests
{
    [Fact]
    public void AShapeGroupThatBindsNothingTakesAVector()
    {
        using var evaluator = new Evaluator();

        var result = evaluator.EvalAll(
            """
            (defmacro within [[lo hi] x]
              (declare (shape [lo hi] x))
              `(<= ~lo ~x ~hi))
            (within [1 5] 3)
            """);

        Assert.Equal("true", result.ToSyntax());
    }

    [Theory]
    [InlineData("(let [name x value 1] x)", "(let [x 1] x)")]
    [InlineData("(using [name x value 1] x)", "(using [x 1] x)")]
    [InlineData("(defgeneric area [parameter shape parameter unit])", "(defgeneric area [shape unit])")]
    [InlineData("(defgeneric area [shape unit])\n(defmethod area [parameter s parameter u] 1)", "(defmethod area [s u] 1)")]
    [InlineData("(defclass A (method M [parameter this parameter y] y))", "(defclass A (method M [this y] y))")]
    public void PartNamesInAVectorAreTakenOut(string source, string corrected)
    {
        using var evaluator = new Evaluator();

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
        var shown = DiagnosticRenderer.Render(error);

        Assert.Contains("of a part", shown.Replace("names of parts", "name of a part"));
        Assert.Contains(corrected, shown);
    }

    [Theory]
    [InlineData("[(:define name :function) doc]", "[foo \"d\"]")]
    [InlineData("((:define name :function) doc)", "(foo \"d\")")]
    public void ADefinitionInAShapedGroupIsSeen(string shape, string call)
    {
        using var evaluator = new Evaluator();
        var parsed = Parser.ParseAll($"(defmacro defthing [[name doc]] (declare (shape {shape})) 1)\n(defthing {call})");
        var forms = new FormsInText(evaluator.Forms, static () => [], () => MacroShapes.Declared(parsed));

        var defined = Defining.In((List)parsed[1], forms);

        Assert.Equal("foo", Assert.Single(defined).Name.ToSyntax());
    }

    [Fact]
    public void ADefWithNoBodyIsNotGivenAFixThatCannotWork()
    {
        using var evaluator = new Evaluator();

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(def (f a))"));

        Assert.Empty(error.Diagnostic.Fixes);
        Assert.Contains("(defn f [a] body...)", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void ANameThatAVectorAlsoWritesIsNotTakenForAMisspelledClause()
    {
        using var evaluator = new Evaluator();

        var result = evaluator.EvalAll(
            """
            (defmacro attempt [[name value] & forms]
              (declare (shape [(:name name) value] & body (:clause finally & cleanup)))
              `(let [~name ~value] ~@forms))
            (attempt [finaly (fn [] 1)] (finaly))
            """);

        Assert.Equal("1", result.ToSyntax());
    }
}
