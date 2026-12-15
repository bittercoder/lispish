using Lispish;

namespace Lispish.Tests;

/// <summary>The opt-in Common Lisp layer: <c>#'f</c> in the reader, and the common-lisp module.</summary>
public class CommonLispTests
{
    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(map #'inc '(1 2))", "(2 3)")]
    [InlineData("(apply #'+ '(1 2))", "3")]
    [InlineData("'#'f", "f")]
    public void ASharpQuoteReadsAsTheFunctionItself(string source, string expected) => Assert.Equal(expected, Eval(source));

    // Every form after the first is run in the same evaluator, after the module is required.
    private static string Cl(string source, string names = "")
    {
        var refer = names.Length == 0 ? "" : $" :refer ({names})";
        return Eval($"(require common-lisp{refer})\n{source}");
    }

    [Fact]
    public void TheModuleShipsWithTheLanguageAndIsRequiredByName() => Assert.Equal("true", Cl("t", "t"));

    [Fact]
    public void TheModuleIsAlsoRequiredByItsFileName() =>
        Assert.Equal("true", Eval("(require \"common-lisp.lsp\" :as cl) cl/t"));

    [Theory]
    [InlineData("(let ((a 1) (b 2)) (+ a b))", "3")]
    [InlineData("(let () 5)", "5")]
    [InlineData("(let (a) a)", "nil")]
    [InlineData("(let ((a 1) b) (list a b))", "(1 nil)")]
    [InlineData("(let ((a 1) (b 2)) (let ((a b) (b a)) (list a b)))", "(2 1)")] // in parallel
    [InlineData("(let* ((a 1) (b (+ a 1))) (list a b))", "(1 2)")]
    [InlineData("(let ((a 1)) (let ((b 2)) (+ a b)))", "3")]
    public void LetTakesNestedBindings(string source, string expected) => Assert.Equal(expected, Cl(source, "let let*"));

    [Theory]
    [InlineData("(cond ((= 1 2) 'a) ((= 1 1) 'b))", "b")]
    [InlineData("(cond (nil 1) (t 2))", "2")]
    [InlineData("(cond ((+ 1 1)))", "2")]
    [InlineData("(cond ((= 1 1) 1 2 3))", "3")]
    [InlineData("(cond (false 1))", "nil")]
    [InlineData("(cond)", "nil")]
    public void CondTakesClauses(string source, string expected) => Assert.Equal(expected, Cl(source, "cond t"));

    [Fact]
    public void WithoutTheModuleLetAndCondAreLispishs() =>
        Assert.Equal("(3 2)", Eval("(list (let (a 1 b 2) (+ a b)) (cond false 1 :else 2))"));

    [Fact]
    public void TheFormsOfOtherMacrosStayLispishs() =>
        Assert.Equal("3", Cl("(defmacro two () `(let (a# 1 b# 2) (+ a# b#))) (two)", "let"));
}
