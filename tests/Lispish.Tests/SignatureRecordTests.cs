using Lispish;

namespace Lispish.Tests;

public class SignatureRecordTests
{
    private static string Eval(Evaluator evaluator, string code) =>
        evaluator.Eval(Parser.ParseAll(code).Single()).ToSyntax();

    [Fact]
    public void EveryBuiltInFunctionMacroAndForm_HasASignature()
    {
        using var evaluator = new Evaluator();
        var names = ((StringValue)evaluator.Eval(Parser.ParseAll(
            "(join \" \" (map (fn [n] (str (lispish-name-name n))) (names :function :macro :generic :special-form)))")
            .First())).Value.Split(' ');

        var missing = names.Distinct().Where(name => evaluator.SignaturesOf(name).Count == 0).Order().ToList();

        Assert.True(missing.Count == 0, "No signature: " + string.Join(" ", missing));
    }

    [Theory]
    [InlineData("(defn f [a &optional (b 1) &key (c 2) d] a)", "(f a &optional (b 1) &key (c 2) d)")]
    [InlineData("(defn f [a & more] a)", "(f a & more)")]
    public void ADefinitionsSignature_IsWrittenAsItsParameters(string definition, string expected)
    {
        using var evaluator = new Evaluator();
        Eval(evaluator, definition);

        Assert.Equal(expected, Assert.Single(evaluator.SignaturesOf("f")).ToString());
    }

    [Fact]
    public void ABuiltInsParameterNames_HaveNoQuotes()
    {
        using var evaluator = new Evaluator();

        Assert.Equal("(\"id\" \"version\")", Eval(evaluator, "(map :name (:parameters (first (signature package))))"));
        Assert.StartsWith("(lisp/map ", new SignatureHelper(evaluator).At("(lisp/map ", 10)!.Label);
    }

    [Fact]
    public void AFormsSignature_SaysWhatMayBeLeftOut()
    {
        using var evaluator = new Evaluator();

        Assert.Equal("(:positional :positional :optional)",
            Eval(evaluator, "(map :kind (:parameters (first (signature if))))"));
    }

    [Fact]
    public void Signature_GivesAMapForEachWayOfCalling()
    {
        using var evaluator = new Evaluator();
        Eval(evaluator, "(defn f \"Says.\" [a &key (c 2)] a)");

        Assert.Equal("\"f\"", Eval(evaluator, "(:name (first (signature f)))"));
        Assert.Equal("\"Says.\"", Eval(evaluator, "(:doc (first (signature f)))"));
        Assert.Equal("(:positional :key)", Eval(evaluator, "(map :kind (:parameters (first (signature f))))"));
        Assert.Equal("(\"a\" \"c\")", Eval(evaluator, "(map :name (:parameters (first (signature f))))"));
        Assert.Equal("\"2\"", Eval(evaluator, "(:default (second (:parameters (first (signature f)))))"));
        Assert.Equal(":unknown", Eval(evaluator, "(:knowledge (first (signature f)))"));
        Assert.Equal("\"f does not say what it returns\"", Eval(evaluator, "(:reason (first (signature f)))"));
        Assert.Equal("2", Eval(evaluator, "(count (signature define))"));
    }
}
