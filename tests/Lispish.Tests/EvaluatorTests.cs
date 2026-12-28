using Lispish;

namespace Lispish.Tests;

public class EvaluatorTests
{
    private static string Eval(string source)
    {
        using var own = new Evaluator();
        return own.Eval(Parser.Parse(source)).ToSyntax();
    }

    [Theory]
    [InlineData("42", "42")]
    [InlineData("\"hi\"", "\"hi\"")]
    [InlineData("nil", "nil")]
    [InlineData(":k", ":k")]
    [InlineData("()", "()")]
    [InlineData("'x", "x")]
    [InlineData("'(1 2)", "(1 2)")]
    [InlineData("(+)", "0")]
    [InlineData("(*)", "1")]
    [InlineData("(+ 1 2)", "3")]
    [InlineData("(+ 1 2 3 4)", "10")]
    [InlineData("(- 10 3)", "7")]
    [InlineData("(- 10 3 2)", "5")]
    [InlineData("(- 5)", "-5")]
    [InlineData("(* 6 7)", "42")]
    [InlineData("(+ (* 2 3) (- 10 4))", "12")]
    [InlineData("(/ 6 3)", "2")]
    [InlineData("(/ 1 2)", "1/2")]
    [InlineData("(/ 2)", "1/2")]
    [InlineData("(+ 1/2 1/3)", "5/6")]
    [InlineData("(+ 1/2 1/2)", "1")]
    [InlineData("(+ 1 2.5)", "3.5")]
    [InlineData("(* 1/2 4.0)", "2.0")]
    [InlineData("(+ 1 1/2 0.5)", "2.0")]
    // contagion: the broader representation wins, in any order
    [InlineData("(+ 1.0 2.1 10b)", "13.1")]
    [InlineData("(+ 1.0 2.1 10.0)", "13.1")]
    [InlineData("(+ 10b 1.0 2.1)", "13.1")]
    [InlineData("(+ 1b 2b)", "3")]
    [InlineData("(+ 200b 100b)", "300")]
    [InlineData("(+ 1b 2)", "3")]
    [InlineData("(+ 1 2N)", "3")]
    [InlineData("(+ 1.5M 1)", "2.5M")]
    [InlineData("(+ 1.5M 1/2)", "2")]
    [InlineData("(+ 1/3 1.5M)", "11/6")]
    [InlineData("(+ 1.5M 1.5)", "3.0")]
    [InlineData("(+ 1.5M 1.5f)", "3f")]
    [InlineData("(+ 1.5f 1)", "2.5f")]
    [InlineData("(+ 1.5f 1.5)", "3.0")]
    [InlineData("(* 2.5M 2)", "5.0M")]
    [InlineData("(/ 1M 4)", "0.25M")]
    [InlineData("(- 5b)", "-5")]
    // explicit conversions
    [InlineData("(double 1/4)", "0.25")]
    [InlineData("(double 3)", "3.0")]
    [InlineData("(decimal 1/4)", "0.25M")]
    [InlineData("(decimal 1/3)", "0.3333333333333333333333333333M")]
    [InlineData("(decimal 2)", "2M")]
    [InlineData("(decimal 0.1)", "0.1M")]
    [InlineData("(float 1/4)", "0.25f")]
    [InlineData("(int 7/2)", "3")]
    [InlineData("(int -7/2)", "-3")]
    [InlineData("(int 3.9)", "3")]
    [InlineData("(int -3.9)", "-3")]
    [InlineData("(int 2.75M)", "2")]
    [InlineData("(byte 200)", "200b")]
    [InlineData("(+ 0.1M 0.2M)", "0.3M")]
    // a decimal that a float/double could not hold faithfully stays a decimal when the float/double converts cleanly
    [InlineData("(+ 1.1234567890M 1.0f)", "2.1234567890M")]
    [InlineData("(+ 1.0f 1.1234567890M)", "2.1234567890M")]
    [InlineData("(- 1.1234567890M 0.5f)", "0.6234567890M")]
    [InlineData("(- 1.1234567890M 0.5)", "0.623456789")]    // 10 digits fit a double, so the double rule applies
    [InlineData("(+ 1.1234567890123456789M 0.5)", "1.6234567890123456789M")]
    [InlineData("(+ 0.1 0.2M)", "0.30000000000000004")]   // 0.2M survives as a double, so the double rule applies
    [InlineData("(+ 0.1M 0.5f)", "0.6f")]                  // 0.1M survives as a float
    [InlineData("(+ 1.1234567890M 1e300)", "1E+300")]       // 1e300 cannot become a decimal, so the double wins
    [InlineData("(+ 1.1234567890M ##Inf)", "##Inf")]
    [InlineData("(decimal 0.30000000000000004)", "0.30000000000000004M")]
    public void Evaluates(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void Addition_PromotesToBigIntegers() =>
        Assert.Equal("9223372036854775808N", Eval("(+ 9223372036854775807 1)"));

    [Fact]
    public void Multiplication_PromotesToBigIntegers() =>
        Assert.Equal("85070591730234615847396907784232501249N", Eval("(* 9223372036854775807 9223372036854775807)"));

    [Fact]
    public void Results_DemoteBackToLong() =>
        Assert.Equal("9223372036854775807", Eval("(- 9223372036854775808N 1)"));

    [Theory]
    [InlineData("undefined-name", "Unbound symbol")]
    [InlineData("(1 2)", "Not a function")]
    [InlineData("(/ 1 0)", "Division by zero")]
    [InlineData("(+ 1 \"a\")", "not a number")]
    [InlineData("(byte 256)", "out of range")]
    [InlineData("(byte -1)", "out of range")]
    [InlineData("(double)", "exactly one argument")]
    [InlineData("(int ##NaN)", "Cannot convert")]
    [InlineData("(decimal ##Inf)", "overflow")]
    [InlineData("(-)", "at least one argument")]
    [InlineData("(quote 1 2)", "exactly one argument")]
    [InlineData("pkg:x", "Unknown .NET type: pkg")]
    public void Errors(string source, string message)
    {
        var e = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void BuiltinErrors_GetTheCallPosition()
    {
        var e = Assert.Throws<EvalException>(() => Eval("\n (double)"));
        Assert.Equal(new SourcePosition(2, 2), e.Position);
    }

    [Fact]
    public void Errors_CarryPositions()
    {
        var e = Assert.Throws<EvalException>(() => Eval("(+ 1\n   foo)"));
        Assert.Equal(new SourcePosition(2, 4), e.Position);
    }
}

public class DefineTests
{
    private static List<string> Run(params string[] sources)
    {
        using var evaluator = new Evaluator();
        return sources.Select(s => evaluator.Eval(Parser.Parse(s)).ToSyntax()).ToList();
    }

    [Fact]
    public void Define_BindsAValueAndReturnsTheName() => Assert.Equal(["x", "42"], Run("(def x 42)", "x"));

    [Fact]
    public void Define_EvaluatesItsExpression() => Assert.Equal(["x", "7"], Run("(def x (+ 3 4))", "x"));

    [Fact]
    public void Define_CanUseEarlierDefinitions() =>
        Assert.Equal(["a", "b", "11"], Run("(def a 5)", "(def b (* a 2))", "(+ a b 1 -5)"));

    [Fact]
    public void Define_CanRebind() => Assert.Equal(["x", "x", "2"], Run("(def x 1)", "(def x 2)", "x"));

    [Fact]
    public void Define_DoesNotEvaluateTheName() => Assert.Equal(["x", "x"], Run("(def x 1)", "(def x 2)").Take(2));

    [Fact]
    public void Define_CanShadowBuiltins() => Assert.Equal(["+", "5"], Run("(def + 5)", "+"));

    [Fact]
    public void Define_ValueCanBeAFunction() => Assert.Equal(["add", "6"], Run("(def add +)", "(add 1 2 3)"));

    [Theory]
    [InlineData("(def () 1)", "expected a symbol")]
    [InlineData("(def x)", "expects")]
    [InlineData("(def x 1 2)", "expects")]
    [InlineData("(def 1 2)", "expected a symbol")]
    [InlineData("(def pkg:x 2)", "expected a symbol")]
    [InlineData("(def x undefined-name)", "Unbound symbol")]
    public void Define_Errors(string source, string message)
    {
        using var own = new Evaluator();
        var e = Assert.Throws<EvalException>(() => own.Eval(Parser.Parse(source)));
        Assert.Contains(message, e.Message);
    }

    // Common Lisp code still calls define, so it keeps its own errors.
    [Fact]
    public void Define_WithNothingToDefineInCommonLisp()
    {
        using var own = new Evaluator();
        var e = Assert.Throws<EvalException>(() => own.Eval(Readers.CommonLisp.ReadOne("(define)")));
        Assert.Contains("expects", e.Message);
    }

    [Fact]
    public void FailedDefine_LeavesTheNameUnbound()
    {
        using var evaluator = new Evaluator();
        Assert.Throws<EvalException>(() => evaluator.Eval(Parser.Parse("(def y (/ 1 0))")));
        Assert.Throws<EvalException>(() => evaluator.Eval(Parser.Parse("y")));
    }
}

public class IfTests
{
    private static string Eval(string source, Evaluator? evaluator = null)
    {
        using var own = new Evaluator();
        return (evaluator ?? own).Eval(Parser.Parse(source)).ToSyntax();
    }

    [Theory]
    [InlineData("(if true 1 2)", "1")]
    [InlineData("(if false 1 2)", "2")]
    [InlineData("(if nil 1 2)", "2")]
    [InlineData("(if 0 1 2)", "1")]            // zero is true
    [InlineData("(if \"\" 1 2)", "1")]          // so is the empty string
    [InlineData("(if () 1 2)", "1")]           // and the empty list, which is distinct from nil
    [InlineData("(if :k 1 2)", "1")]
    [InlineData("(if 0.0 1 2)", "1")]
    [InlineData("(if true 1)", "1")]
    [InlineData("(if false 1)", "nil")]
    [InlineData("(if nil 1)", "nil")]
    [InlineData("(if (+ 1 2) (* 2 3) (/ 1 0))", "6")]
    [InlineData("(if (if false true nil) 1 2)", "2")]
    [InlineData("(if true (if false 1 2) 3)", "2")]
    public void Evaluates(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void OnlyTheChosenBranchIsEvaluated()
    {
        // Evaluating the other branch would raise a division by zero or an unbound-symbol error.
        Assert.Equal("1", Eval("(if true 1 (/ 1 0))"));
        Assert.Equal("2", Eval("(if false (/ 1 0) 2)"));
        Assert.Equal("nil", Eval("(if false undefined)"));
    }

    [Fact]
    public void TheTestIsEvaluatedExactlyOnce()
    {
        using var evaluator = new Evaluator();
        Eval("(def n 0)", evaluator);
        Assert.Equal("1", Eval("(if (def n 1) n 2)", evaluator)); // define returns a symbol, which is true
    }

    [Fact]
    public void Quoted_Nil_And_False_AreFalsy() => Assert.Equal("2", Eval("(if 'nil 1 2)"));

    [Theory]
    [InlineData("(if)")]
    [InlineData("(if true)")]
    [InlineData("(if true 1 2 3)")]
    public void WrongShape_Errors(string source)
    {
        var e = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Contains("if expects", e.Message);
    }

    [Fact]
    public void ErrorInTest_Propagates() => Assert.Throws<EvalException>(() => Eval("(if (/ 1 0) 1 2)"));

    [Fact]
    public void IsTruthy_OnlyNilAndFalseAreFalse()
    {
        Assert.False(Evaluator.IsTruthy(NilValue.Instance));
        Assert.False(Evaluator.IsTruthy(BooleanValue.False));
        Assert.True(Evaluator.IsTruthy(BooleanValue.True));
        Assert.True(Evaluator.IsTruthy(new IntValue(0)));
        // A host's code can give null, which is neither nil nor false.
        Assert.True(Evaluator.IsTruthy(null!));
    }
}

public class LambdaTests
{
    private static List<string> Run(params string[] sources)
    {
        using var evaluator = new Evaluator { MaxCallDepth = 200 };
        return sources.Select(s => evaluator.Eval(Parser.Parse(s)).ToSyntax()).ToList();
    }

    private static string Last(params string[] sources) => Run(sources)[^1];

    private static void Fails(string message, params string[] sources)
    {
        var e = Assert.Throws<EvalException>(() => Run(sources));
        Assert.Contains(message, e.Message);
    }

    private static void CommonLispFails(string message, string source)
    {
        using var evaluator = new Evaluator();
        var e = Assert.Throws<EvalException>(() => evaluator.Eval(Readers.CommonLisp.ReadOne(source)));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void Lambda_IsAFunctionValue() => Assert.Equal("#<function>", Last("(fn [x] x)"));

    [Fact]
    public void Lambda_CanBeCalledImmediately() => Assert.Equal("7", Last("((fn [x y] (+ x y)) 3 4)"));

    [Fact]
    public void Lambda_WithNoParameters() => Assert.Equal("5", Last("((fn [] 5))"));

    [Fact]
    public void Lambda_BodyReturnsTheLastExpression() => Assert.Equal("3", Last("((fn [] 1 2 3))"));

    [Fact]
    public void Lambda_BodyExpressionsRunInOrder() =>
        Assert.Equal("2", Last("(def n 0)", "((fn [] (def n 2) n))")); // define is local to the call

    [Fact]
    public void Lambda_ArgumentsAreEvaluated() => Assert.Equal("10", Last("((fn [x] (* x 2)) (+ 2 3))"));

    [Fact]
    public void Lambda_ParametersShadowOuterNames() =>
        Assert.Equal(["x", "f", "100", "1"], Run("(def x 1)", "(defn f [x] (* x 10))", "(f 10)", "x"));

    [Fact]
    public void Define_WithFunctionSyntax() =>
        Assert.Equal(["square", "81"], Run("(defn square [n] (* n n))", "(square 9)"));

    [Fact]
    public void Define_NamesTheFunction() =>
        Assert.Equal(["inc", "#<function inc>"], Run("(defn inc [n] (+ n 1))", "inc"));

    [Fact]
    public void Define_NamesAnAnonymousFunctionBoundToIt() =>
        Assert.Equal(["g", "#<function g>", "3"], Run("(def g (fn [n] (+ n 1)))", "g", "(g 2)"));

    [Fact]
    public void Closures_CaptureTheirEnvironment() =>
        Assert.Equal(["make-adder", "add5", "12"],
            Run("(defn make-adder [n] (fn [x] (+ x n)))", "(def add5 (make-adder 5))", "(add5 7)"));

    [Fact]
    public void Closures_KeepSeparateEnvironments() =>
        Assert.Equal(["make-adder", "a", "b", "11", "102"], Run(
            "(defn make-adder [n] (fn [x] (+ x n)))",
            "(def a (make-adder 1))",
            "(def b (make-adder 2))",
            "(a 10)",
            "(b 100)"));

    [Fact]
    public void Functions_CanBeArguments() =>
        Assert.Equal("16", Last("(defn twice [f x] (f (f x)))", "(twice (fn [n] (* n n)) 2)"));

    [Fact]
    public void Functions_CanBeReturnedAndCalledDirectly() =>
        Assert.Equal("8", Last("(defn make-adder [n] (fn [x] (+ x n)))", "((make-adder 3) 5)"));

    [Fact]
    public void Functions_CanCallBuiltinsPassedAsValues() =>
        Assert.Equal("6", Last("(defn apply2 [f a b] (f a b))", "(apply2 + 2 4)"));

    [Fact]
    public void Recursion_Works() =>
        Assert.Equal(["f", "done"], Run("(defn f [again] (if again (f false) 'done))", "(f true)"));

    [Fact]
    public void MutualRecursion_Works() =>
        Assert.Equal("done", Last(
            "(defn ping [again] (if again (pong false) 'done))",
            "(defn pong [again] (if again (ping false) 'done))",
            "(ping true)"));

    [Fact]
    public void Lambda_ErrorsReportTheCallPosition()
    {
        using var evaluator = new Evaluator();
        evaluator.Eval(Parser.Parse("(defn f [x] x)"));
        var e = Assert.Throws<EvalException>(() => evaluator.Eval(Parser.Parse("\n  (f 1 2)")));
        Assert.Equal(new SourcePosition(2, 3), e.Position);
    }

    [Fact] public void WrongArgumentCount_TooFew() => Fails("takes 2 argument(s) but was given 1", "(defn f [a b] a)", "(f 1)");
    [Fact] public void WrongArgumentCount_TooMany() => Fails("takes 0 argument(s) but was given 1", "((fn [] 1) 2)");
    [Fact] public void Lambda_NeedsAParameterList() => CommonLispFails("lambda expects", "(lambda x x)");
    [Fact] public void Lambda_NeedsABody() => CommonLispFails("lambda expects", "(lambda (x))");
    [Fact] public void Lambda_ParametersMustBeSymbols() => Fails("must be symbols", "(fn [1] 1)");
    [Fact] public void Lambda_ParametersMustBeUnique() => Fails("Duplicate parameter: x", "(fn [x x] x)");
    [Fact] public void Define_FunctionNeedsAName() => CommonLispFails("expected a function name", "(define (1 x) x)");
    [Fact] public void Define_FunctionNeedsABody() => CommonLispFails("at least one body", "(define (f x))");
    [Fact] public void CallingANonFunction_Errors() => Fails("Not a function", "(def x 1)", "(x 2)");

    [Fact]
    public void RunawayRecursion_IsReportedNotCrashed() =>
        Fails("Call depth exceeded 200", "(defn loop [n] (+ 1 (loop n)))", "(loop 1)"); // not a tail call

    [Theory]
    [InlineData("(clear)")]
    [InlineData("  (clear)  ")]
    public void TheReplClearsTheScreen(string command)
    {
        var output = new StringWriter();
        Repl.Run(new StringReader(command), output);
        // Home the cursor, then clear the screen and the scrollback.
        Assert.Contains("\u001b[H\u001b[2J\u001b[3J" + Repl.Prompt, output.ToString());
        Assert.DoesNotContain("Error", output.ToString());
    }

    [Fact]
    public void DepthIsRestoredAfterAnError()
    {
        using var evaluator = new Evaluator { MaxCallDepth = 5 };
        evaluator.Eval(Parser.Parse("(defn f [n] (if n (+ 1 (f n)) 0))"));
        for (var i = 0; i < 3; i++)
            Assert.Throws<EvalException>(() => evaluator.Eval(Parser.Parse("(f 1)")));
        Assert.Equal("0", evaluator.Eval(Parser.Parse("(f false)")).ToSyntax()); // would fail if depth leaked
    }
}

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public class ReplTests
{
    private static string Run(string input)
    {
        var output = new StringWriter();
        Repl.Run(new StringReader(input), output);
        return output.ToString().ReplaceLineEndings("\n");
    }

    [Fact]
    public void PrintsEvaluatedResults()
    {
        var output = Run("(+ 1 2)\n(- 10 4)\n");
        Assert.Contains("> 3\n", output);
        Assert.Contains("> 6\n", output);
    }

    [Fact]
    public void MultipleExpressionsOnOneLine_PrintEach() =>
        Assert.Contains("> 3\n2\n", Run("(+ 1 2) (+ 1 1)\n"));

    [Fact]
    public void MultiLineInput_ContinuesUntilComplete()
    {
        var output = Run("(+ 1\n 2)\n");
        Assert.Contains(". 3\n", output);
    }

    [Fact]
    public void Errors_AreReportedAndTheLoopContinues()
    {
        var output = Run("(/ 1 0)\nfoo\n(+ 1 1)\n");
        Assert.Contains("error: Division by zero", output);
        Assert.Contains("nothing is named foo", output);
        Assert.Contains("1 │ (/ 1 0)", output);
        Assert.Contains("> 2\n", output);
    }

    [Fact]
    public void ParseErrors_AreReportedAndTheLoopContinues()
    {
        var output = Run(")\n(+ 1 1)\n");
        Assert.Contains("error: Parse error", output);
        Assert.Contains("^ Unexpected ')'", output);
        Assert.Contains("> 2\n", output);
    }

    [Fact]
    public void Definitions_PersistAcrossLines() =>
        Assert.Contains("> 10\n", Run("(def x 4)\n(+ x 6)\n"));

    [Fact]
    public void Exit_StopsTheLoop() => Assert.DoesNotContain("99", Run("(exit)\n(+ 99 0)\n"));

    [Fact]
    public void ThePromptsAreShortAndLineUp()
    {
        Assert.Equal("> ", Repl.Prompt);
        Assert.Equal(". ", Repl.ContinuationPrompt);
    }

    [Fact]
    public void BlankLines_AreIgnored() => Assert.Contains("> > 3\n", Run("\n(+ 1 2)\n"));
}
