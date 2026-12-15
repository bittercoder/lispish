using Lispish;

namespace Lispish.Tests;

/// <summary>The definitions every program starts with, which are written in Lispish in core.lsp.</summary>
public class CoreTests
{
    private static string Eval(string source, int maxDepth = 10_000)
    {
        var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(nil? nil)", "true")]
    [InlineData("(nil? '())", "false")] // the empty list is distinct from nil
    [InlineData("(nil? 0)", "false")]
    [InlineData("(null? '())", "true")]
    [InlineData("(null? nil)", "true")]
    [InlineData("(null? '(1))", "false")]
    [InlineData("(null? 0)", "false")]
    [InlineData("(null? \"\")", "false")]
    [InlineData("(when true 1 2)", "2")]
    [InlineData("(when false (undefined))", "nil")]
    [InlineData("(unless false 1 2)", "2")]
    [InlineData("(unless true (undefined))", "nil")]
    [InlineData("(-> 5)", "5")]
    [InlineData("(-> 5 (- 1) (list 2))", "(4 2)")]
    [InlineData("(-> '(1 2) rest first)", "2")]
    [InlineData("(-> \"abc\" .ToUpper (.Substring 1) .Length)", "2")]
    [InlineData("(->> 5 (- 1))", "-4")]
    [InlineData("(->> '(1 2 3) (map (lambda (n) (* n 10))) (take 2))", "(10 20)")]
    [InlineData("(->> '(1 2) rest)", "(2)")]
    [InlineData("(.ToString (doto (new System.Text.StringBuilder) (.Append \"a\") (.Append \"b\")))", "\"ab\"")]
    [InlineData("(doto 5 (+ 1))", "5")] // the steps are for their effect: the value itself comes back
    [InlineData("(let (s (new System.Text.StringBuilder)) (dotimes (i 3) (.Append s i)) (.ToString s))", "\"012\"")]
    [InlineData("(dotimes (i 3) i)", "nil")]
    [InlineData("(dotimes (i 3 i))", "3")]
    [InlineData("(let (s 0) (dotimes (i 4 (list s i)) (set! s (+ s i))))", "(6 4)")]
    [InlineData("(list? '(1))", "true")]
    [InlineData("(list? 1)", "false")]
    // a name used by the program does not upset a core macro
    [InlineData("(let (limit 2 loop 3 list 4) (dotimes (i limit) (+ i loop list)))", "nil")]
    public void Works(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(not nil)", "true")]
    [InlineData("(not 0)", "false")]
    [InlineData("(identity 5)", "5")]
    [InlineData("((constantly 7) 1 2 3)", "7")]
    [InlineData("((complement list?) 1)", "true")]
    [InlineData("((complement <) 1 2)", "false")]
    [InlineData("((comp) 4)", "4")]
    [InlineData("((comp (lambda (n) (* n 10)) +) 1 2)", "30")]
    [InlineData("((comp first rest rest) '(1 2 3))", "3")]
    [InlineData("((partial - 10) 1 2)", "7")]
    [InlineData("((partial list))", "()")]
    public void FunctionHelpers(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(second '(1 2 3))", "2")]
    [InlineData("(last '(1 2 3))", "3")]
    [InlineData("(last '())", "nil")]
    [InlineData("(last nil)", "nil")]
    [InlineData("(last (map identity '(1 2)))", "2")]
    [InlineData("(some (lambda (n) (and (> n 1) (* n 10))) '(1 2 3))", "20")]
    [InlineData("(some list? '(1 2))", "nil")]
    [InlineData("(some list? nil)", "nil")]
    [InlineData("(every? list? '(() ()))", "true")]
    [InlineData("(every? list? '(() 1))", "false")]
    [InlineData("(every? list? nil)", "true")]
    public void SequenceHelpers(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void SequenceHelpersLoopWithoutNesting() => Assert.Equal("100000", Eval("""
        (define (numbers n) (lazy-seq (cons n (numbers (+ n 1)))))
        (define xs (take 100000 (numbers 1)))
        (when (and (every? (lambda (n) (> n 0)) xs) (some (lambda (n) (= n 100000)) xs))
          (last xs))
        """, maxDepth: 10));

    [Theory]
    [InlineData("(if-let (x 1) (+ x 1) 0)", "2")]
    [InlineData("(if-let (x nil) x 0)", "0")]
    [InlineData("(if-let (x false) x)", "nil")]
    [InlineData("(let (x 5) (if-let (x nil) 1 x))", "5")] // the name is bound only for the first branch
    [InlineData("(when-let (x 2) (define y x) (+ y 1))", "3")]
    [InlineData("(when-let (x nil) (undefined))", "nil")]
    [InlineData("(case 2 1 \"one\" 2 \"two\")", "\"two\"")]
    [InlineData("(case 3 1 \"one\" \"many\")", "\"many\"")]
    [InlineData("(case \"a\" 1 2 \"a\" 3)", "3")]
    // the values to match are constants, and a list of them matches any one
    [InlineData("(case 'b a 1 b 2)", "2")]
    [InlineData("(case :c (:a :b) 1 (:c :d) 2)", "2")]
    [InlineData("(case 1 1 :yes (undefined))", ":yes")]
    [InlineData("(let (n (new System.Text.StringBuilder)) (case (.Length (.Append n \"x\")) 0 0 1 (.ToString n)))", "\"x\"")]
    [InlineData("(let (s (new System.Text.StringBuilder)) (doseq (x '(1 2 3)) (.Append s x)) (.ToString s))", "\"123\"")]
    [InlineData("(doseq (x '(1 2)) x)", "nil")]
    [InlineData("(doseq (x nil) (undefined))", "nil")]
    [InlineData("(doseq (x '(1)))", "nil")]
    public void BindingMacros(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void DoseqLoopsWithoutNesting() => Assert.Equal("nil", Eval("""
        (define (numbers n) (lazy-seq (cons n (numbers (+ n 1)))))
        (doseq (x (take 100000 (numbers 1))) x)
        """, maxDepth: 10));

    [Theory]
    [InlineData("(try (case 3 1 :a) (catch NoMatchingClause e (.Value e)))", "3")]
    [InlineData("(try (case :k) (catch NoMatchingClause e (.Value e)))", ":k")]
    [InlineData("(try (case 3 1 :a) (catch System.ArgumentException e (.Message e)))", "\"case: no clause matches 3\"")]
    [InlineData("(try (case \"s\") (catch NoMatchingClause e (.Message e)))", "\"case: no clause matches \\\"s\\\"\"")]
    [InlineData("(try (case nil) (catch NoMatchingClause e (.Message e)))", "\"case: no clause matches nil\"")]
    [InlineData("(try (case '(a 1)) (catch NoMatchingClause e (.Message e)))", "\"case: no clause matches (a 1)\"")]
    [InlineData("(case 3 1 :a nil)", "nil")] // a default of nil is still a default
    public void CaseThrowsWhenNothingMatches(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void CoreExceptionsAreTheSameTypeInEveryEvaluator()
    {
        const string source = "(.GetHashCode (.GetType (new NoMatchingClause \"m\" 1)))";
        Assert.Equal(Eval(source), Eval(source));
    }

    // moving an error to the program's call keeps what .NET threw
    [Theory]
    [InlineData("(try ((partial System.Int32:Parse \"z\")) (catch System.FormatException e 1))", "1")]
    [InlineData("(try (map (partial System.Int32:Parse) '(\"z\")) (first (map (partial System.Int32:Parse) '(\"z\"))) "
        + "(catch System.FormatException e 1))", "1")]
    public void DotNetExceptionsFromCoreCanBeCaught(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    // core.lsp is not the program's source, so a position in it would only mislead
    [Theory]
    [InlineData("\n  ((partial 5) 1)", "(line 2, column 3)")]
    [InlineData("\n  ((comp 5 identity) 1)", "(line 2, column 3)")]
    [InlineData("(define (f)\n  ((partial 5) 1))\n(f)", "(line 2, column 3)")]
    [InlineData("\n  (map (partial 5) '(1))", "(line 2, column 3)")]
    // an error in the program's own function keeps its position
    [InlineData("((partial map (lambda (x)\n (undefined))) '(1))", "(line 2, column 3)")]
    [InlineData("((comp (lambda (x)\n (undefined))) 1)", "(line 2, column 3)")]
    public void ErrorsAreReportedInTheProgram(string source, string position) =>
        Assert.EndsWith(position, Assert.Throws<EvalException>(() => Eval(source)).Message);

    [Fact]
    public void DotimesLoopsWithoutNesting() => Assert.Equal("nil", Eval("(dotimes (i 100000) i)", maxDepth: 2));

    [Fact]
    public void CoreIsEmbeddedInTheAssembly() =>
        Assert.Contains("Lispish.core.lsp", typeof(Evaluator).Assembly.GetManifestResourceNames());

    [Fact]
    public void TheyAreListedAsMacros() => Assert.Contains("#<macro unless>", Eval("(names :macro)"));
}

public class MacroHighlightingTests
{
    [Fact]
    public void AMacrosParametersAreNotHighlightedAsACall()
    {
        const string source = "(defmacro m (x y) (list x))";
        var styles = Highlighter.Classify(source);
        Assert.Equal(Style.Plain, styles[source.IndexOf("x y", StringComparison.Ordinal)]);
        Assert.Equal(Style.Head, styles[source.IndexOf("list", StringComparison.Ordinal)]);
    }
}
