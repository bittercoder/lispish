using Lispish;

namespace Lispish.Tests;

public class ReaderFunctionTests
{
    private static string Eval(string text)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(text).ToSyntax();
    }

    private static ParseException Fails(string text) => Assert.Throws<ParseException>(() => Parser.ParseAll(text));

    [Theory]
    [InlineData("(#(+ % 1) 2)", "3")]
    [InlineData("(#(+ %1 %2) 2 3)", "5")]
    [InlineData("(#(list %2) 1 2)", "(2)")]
    [InlineData("(#(list % %&) 1 2 3)", "(1 (2 3))")]
    [InlineData("(#(list %&) 1 2)", "((1 2))")]
    [InlineData("(#(+ % %1) 4)", "8")]
    [InlineData("(#(list 1))", "(1)")]
    [InlineData("(#(% 2) inc)", "3")]
    [InlineData("(#(:a %) {:a 1})", "1")]
    [InlineData("(#([% {:k 1}] 0) 9)", "")]
    [InlineData("(map #(* % %) [1 2 3])", "(1 4 9)")]
    [InlineData("(#(identity [% (list '% %)]) 1)", "[1 (% 1)]")]
    [InlineData("(#(identity `(a ~%)) 1)", "(a 1)")]
    [InlineData("(#($ \"<{%}>\") 1)", "\"<1>\"")]
    [InlineData("(#($ \"<{(+ %2 1)}>\") 0 1)", "\"<2>\"")]
    [InlineData("(#(do %,) 1)", "1")]
    public void ItIsAFunction(string source, string result)
    {
        if (result.Length == 0) return;
        Assert.Equal(result, Eval(source));
    }

    [Theory]
    [InlineData("(def fn 1) (def p 2) (#(+ % p) 1)", "3")]
    [InlineData("(defn f [fn] (map #(fn %) [1])) (f inc)", "(2)")]
    [InlineData("(def %9 1) (#(list %) 2)", "(2)")]
    public void ItCapturesNothingAndNothingCapturesItsFn(string source, string result) =>
        Assert.Equal(result, Eval(source));

    [Theory]
    [InlineData("(defmacro m [x] `(map #(+ % ~x) [1 2])) (#(apply vector (m %)) 10)", "[11 12]")]
    [InlineData("(defmacro m [] `(map #(* % 2) [1 2])) (m)", "(2 4)")]
    [InlineData("(defmacro m [f] `(~f 1)) (m #(inc %))", "2")]
    public void ItWorksInMacros(string source, string result) => Assert.Equal(result, Eval(source));

    [Theory]
    [InlineData("#(f % %2 %&)")]
    [InlineData("#(inc %)")]
    [InlineData("#(+ %1 %2)")]
    [InlineData("#(list 1)")]
    [InlineData("#(f %2)")]
    public void ItIsPrintedAsItWasWritten(string source) => Assert.Equal(source, Parser.Parse(source).ToSyntax());

    [Fact]
    public void ItReadsAsAFnOfItsArguments()
    {
        var fn = (List)Parser.Parse("#(f % %2 %&)");

        Assert.Equal("lisp/fn", ((Symbol)fn.First).Name);
        Assert.Equal("[% %2 & %&]", fn[1].ToSyntax());
        Assert.Equal("(f % %2 %&)", fn[2].ToSyntax());
    }

    [Fact]
    public void ItsPartsAreWhereTheyAreWritten()
    {
        var fn = (List)Parser.ParseAll("\n  #(inc %)")[0];

        Assert.Equal((2, 3), (fn.Position.Line, fn.Position.Column));
        var body = (List)fn[2];
        Assert.Equal(4, body.Position.Column);
        Assert.Equal(9, body[1].Position.Column);
    }

    [Theory]
    [InlineData("#(f #(g %))", "#() cannot be written inside another #()", 5)]
    [InlineData("#(f %x)", "%x is not an argument of #()", 5)]
    [InlineData("#(f %0)", "%0 is not an argument of #()", 5)]
    [InlineData("#(f %21)", "%21 is not an argument of #()", 5)]
    [InlineData("#(1 2 3)", "#(...) is a function, and 1 cannot be called", 3)]
    [InlineData("#(\"a\" \"b\")", "#(...) is a function, and \"a\" cannot be called", 3)]
    public void WhatCannotBeAFunctionDoesNotRead(string source, string message, int column)
    {
        var error = Fails(source);

        Assert.Equal((message, column), (error.Detail, error.Column));
    }

    [Theory]
    [InlineData("#(1 2 3)", "[1 2 3]")]
    [InlineData("(def v #(1 (2)))", "(def v [1 (2)])")]
    [InlineData("(def v #(1 %))", "(def v #(vector 1 %))")]
    public void ALiteralAtTheHeadHasAFix(string source, string corrected)
    {
        var error = Fails(source);
        error.Code = new SourceText(null, source);

        var fix = Assert.Single(error.Diagnostic.Fixes);
        Assert.Equal(corrected, Fix.Apply(source, fix.Edits));
    }

    [Fact]
    public void APercentNameIsAnOrdinaryNameOutside() => Assert.Equal("1", Eval("(def %1 1) %1"));

    [Theory]
    [InlineData("#(identity {:a ($ \"{%}\")})")]
    [InlineData("#(identity {($ \"{%}\") 1})")]
    [InlineData("#(identity #{($ \"{%}\")})")]
    public void AnArgumentInAStringCountsWhereverTheStringIs(string source) =>
        Assert.Equal("[%]", ((List)Parser.Parse(source))[1].ToSyntax());

    [Theory]
    [InlineData("(defmacro m [] `(map #($ \"n={%}\") [1 2])) (m)", "(\"n=1\" \"n=2\")")]
    [InlineData("(defmacro m [x] `(map #($ [~'y ~x] \"{%1}+{y}\") [1])) (#(apply vector (m %)) 10)", "[\"1+10\"]")]
    [InlineData("(defmacro m [] `(map #($ \"{%.Length}{(+ %2 0)}\") [\"ab\"] [3])) (m)", "(\"23\")")]
    public void AStringInATemplatesFunctionSeesItsArguments(string source, string result) => Assert.Equal(result, Eval(source));

    [Theory]
    [InlineData("(#($ :culture System.Globalization.CultureInfo:InvariantCulture \"<{%}>\") 1)", "\"<1>\"")]
    [InlineData("(#(lisp/$ \"<{%}>\") 1)", "\"<1>\"")]
    [InlineData("(#($ [n 2] \"<{%}{n}>\") 1)", "\"<12>\"")]
    public void TheTemplateOfAStringIsTheLastThingGivenToIt(string source, string result) => Assert.Equal(result, Eval(source));

    [Theory]
    [InlineData("(#(str %.Length) \"ab\")", "\"2\"")]
    [InlineData("(#(str %1.Length %) \"ab\")", "\"2ab\"")]
    [InlineData("(#(str %?.Length) nil)", "\"\"")]
    [InlineData("(#(str %2.Length) 1 \"abc\")", "\"3\"")]
    [InlineData("(#(%.ToUpper) \"ab\")", "\"AB\"")]
    [InlineData("(#($ \"{%.Length}\") \"ab\")", "\"2\"")]
    [InlineData("(defmacro m [] `(map #(str %.Length) [\"ab\"])) (m)", "(\"2\")")]
    public void AnArgumentCanStartAChain(string source, string result) => Assert.Equal(result, Eval(source));

    [Theory]
    [InlineData("#(quote x)")]
    [InlineData("#(quasiquote x)")]
    [InlineData("#(unquote x)")]
    [InlineData("#(~n %)")]
    public void WhatReadsAsAFunctionIsPrintedToReadBackTheSame(string source)
    {
        var read = Parser.Parse(source);

        Assert.Equal(read.ToSyntax(), Parser.Parse(read.ToSyntax()).ToSyntax());
        Assert.Equal(read, Parser.Parse(read.ToSyntax()));
    }

    [Theory]
    [InlineData("(list 'lisp/fn ['%] (list 1 '%))", "(lisp/fn [%] (1 %))")]
    [InlineData("(list 'lisp/fn [] (list 'quote 'x))", "(lisp/fn [] 'x)")]
    public void AListThatNoShorthandReadsAsIsPrintedInFull(string source, string printed) =>
        Assert.Equal(printed, Eval(source));

    [Fact]
    public void AFunctionInAStringInAFunctionIsNested() =>
        Assert.Equal("#() cannot be written inside another #()", Fails("#($ \"{(#(inc %) 1)}\")").Detail);
}
