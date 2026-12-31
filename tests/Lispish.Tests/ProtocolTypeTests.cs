namespace Lispish.Tests;

public class ProtocolTypeTests
{
    private const string Show = """
        (defprotocol Show (show [x (indent :type Integer)] :returns String))
        (extend int Show (show [x indent] (str indent ":" x)))

        """;

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private static string Fails(string source) => Assert.Throws<EvalException>(() => Run(source)).Message;

    [Theory]
    [InlineData("(show 5 2)", "\"2:5\"")]
    [InlineData("(defn f [(s :type Show)] (show s 1)) (f 5)", "\"1:5\"")]
    [InlineData("(defn f [(xs :type (List Show))] (count xs)) (f (list 1 2))", "2")]
    [InlineData("(apply show (list 5 2))", "\"2:5\"")]
    [InlineData("(matches? Show 5)", "true")]
    [InlineData("(matches? Show \"a\")", "false")]
    public void AProtocolIsATypeAndItsFunctionsWork(string source, string expected) => Assert.Equal(expected, Run(Show + source));

    [Fact]
    public void WhatSatisfiesMayGrow() => Assert.Equal("1", Run(Show + """
        (def a (matches? (List Show) (list "a")))
        (extend string Show (show [x indent] x))
        (if (and (not a) (matches? (List Show) (list "a"))) 1 0)
        """));

    [Theory]
    [InlineData("(defn f [(s :type Show)] s) (f \"a\")", "f: s must be a value that satisfies Show")]
    [InlineData("(show 5 \"a\")", "show: indent must be Integer")]
    [InlineData("(apply show (list 5 \"a\"))", "show: indent must be Integer")]
    [InlineData("(map (fn [n] (show n n)) (list \"a\"))", "show: no method")]
    public void WhatDoesNotFitIsRefused(string source, string message) => Assert.StartsWith(message, Fails(Show + source));

    [Theory]
    [InlineData("(show 1.5 0)")]
    [InlineData("(def all (map show (list 1.5) (list 0))) (count all)")]
    [InlineData("(defn f [] (show 1.5 0)) (f)")]
    public void AWrongResultNamesTheProtocolsDeclaration(string call)
    {
        var error = Assert.Throws<EvalException>(() => Run(Show + "(extend double Show (show [x indent] x))\n" + call));
        Assert.StartsWith("show: the result must be String", error.Message);
        Assert.Contains("the protocol Show declares the result here", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void AMisspelledKeyOfAShapeIsRefused() => Assert.Contains("widht", Fails("""
        (defprotocol p (f [x (o :type {:width (Optional Integer)})]))
        (extend int p (f [x o] x))
        (f 1 {:widht 3})
        """));

    [Theory]
    [InlineData("(defprotocol p (f [(x :type Integer)]))", "takes no type")]
    [InlineData("(defprotocol p (f [x k] :returns (match-arg k :s String :n Integer)))", "takes no match-arg")]
    [InlineData("(defprotocol p (f [x] :returns))", "no type follows :returns")]
    [InlineData("(defprotocol p (f [x (y :type Nope)]))", "unknown type Nope")]
    public void AWrongSignatureIsSaid(string source, string message) => Assert.Contains(message, Fails(source));

    [Fact]
    public void ASignatureMayNameItsOwnProtocol() => Assert.Equal("true", Run("""
        (defprotocol Same (same? [x (y :type Same)] :returns Boolean))
        (extend int Same (same? [x y] (= x y)))
        (same? 1 1)
        """));

    [Fact]
    public void AnUntypedProtocolIsAsBefore() => Assert.Equal("1", Run("""
        (defprotocol p (f [x]))
        (extend int p (f [x] x))
        (f 1)
        """));
}
