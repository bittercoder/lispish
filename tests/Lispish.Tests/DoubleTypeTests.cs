using Lispish.LanguageServer;
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DoubleTypeTests
{
    private const string FromJson = "(defrecord P [(x :type Double) (y :type (or Double String)) (z :type (or Double nil)) "
        + "(w :type (List Double)) (v :type (or Integer Double))]) "
        + "(def json (System.Text.Json.JsonSerializer:Serialize (cast object (P 2.0 3.0 4.0 (list 5.0) 6)))) "
        + "(def p (System.Text.Json.JsonSerializer:Deserialize<P> json)) ";

    private const string Area = "(defn area [(w :type Double) (h :type Double)] :returns Double (/ w h)) ";

    [Theory]
    [InlineData("(matches? Double 1)", "false")]
    [InlineData("(matches? Double 1.0)", "true")]
    [InlineData("(matches? Double (double 1))", "true")]
    [InlineData("(matches? Double (cast Double 1))", "true")]
    [InlineData("(matches? System.Double 1)", "false")]
    [InlineData("(matches? double 1)", "false")]
    [InlineData("(matches? Double 1M)", "false")]
    [InlineData("(matches? Double (cast Single 1.5))", "false")]
    [InlineData("(matches? Single 1)", "false")]
    [InlineData("(matches? Single 1.5)", "false")]
    [InlineData("(matches? Single (cast Single 1.5))", "true")]
    [InlineData("(matches? (List Double) (list 1.0 2))", "false")]
    [InlineData("(matches? (or Double nil) nil)", "true")]
    [InlineData("(matches? Ratio 1)", "true")]
    [InlineData("(matches? Int32 1)", "true")]
    public void Only_a_double_is_a_Double(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData(Area + "(area 1 3)")]
    [InlineData("(defn one [] :returns Double 1) (one)")]
    [InlineData("(defrecord P [(x :type Double)]) (P 1)")]
    [InlineData("(defrecord P :struct [(x :type Double)]) (P 1)")]
    [InlineData("(deftype Metres :distinct Double) (Metres 1)")]
    public void An_integer_is_converted_in_both_modes_and_when_run(string source)
    {
        foreach (var mode in (string[])["loose", "strict"])
            Assert.DoesNotContain(new Checker(() => new Evaluator()).CheckText($"(language :types :{mode})\n{source}"),
                f => f.Severity == 1);
        Eval(source);
    }

    [Theory]
    [InlineData(Area + "(area 1M 1.0)")]
    [InlineData("(def (x :type Double) 1)")]
    public void What_has_no_conversion_is_refused_in_both_modes_and_when_run(string source)
    {
        foreach (var mode in (string[])["loose", "strict"])
            Assert.Contains(new Checker(() => new Evaluator()).CheckText($"(language :types :{mode})\n{source}"),
                f => f.Severity == 1);
        Assert.Throws<EvalException>(() => Eval(source));
    }

    [Theory]
    [InlineData("(defclass C (method M [this] double 2)) (println (.M (new C)))")]
    [InlineData("(defclass C (method M [this (n Integer)] Double n)) (println (.M (new C) 2))")]
    [InlineData("(defrecord R [(x :type Double)] (:members (method M [this] Double 2))) (println (.M (R 1.0)))")]
    [InlineData("(defclass C (property P double)) (def c (new C)) (set! (.P c) 3)")]
    [InlineData("(def d (new System.Collections.Generic.Dictionary<string,double>)) (.Add d \"a\" 1) (put! d \"b\" 2)")]
    [InlineData("(def l (new System.Collections.Generic.List<double>)) (.Add l 1) (.Insert l 0 2) (set! (.Item l 0) 3) (.Count l)")]
    public void What_dotnet_converts_is_not_reported(string source)
    {
        Assert.DoesNotContain(new Checker(() => new Evaluator()).CheckText("(language :types :loose)\n" + source),
            f => f.Severity == 1);
        Eval(source);
    }

    [Theory]
    [InlineData(Area + "(area 1.0 4.0)", "0.25")]
    [InlineData(Area + "(area (double 1) (double 4))", "0.25")]
    [InlineData("(System.Math.Sqrt 4)", "2.0")]
    [InlineData(FromJson + "(list (:x p) (:y p) (:z p) (:w p) (:v p))", "(2.0 3.0 4.0 (5.0) 6)")]
    [InlineData("(.Add (new System.Collections.Generic.List<double>) 1)", "nil")]
    public void A_double_and_a_call_to_dotnet_still_work(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(defn f [(d :type (MutableDictionary String Double))] :returns Any (put! d \"a\" 1))")]
    [InlineData("(defclass C (property P double)) (def c (new C)) (set! (.P c) \"a\")")]
    public void What_dotnet_may_not_convert_is_still_reported(string source) =>
        Assert.Contains(new Checker(() => new Evaluator()).CheckText("(language :types :loose)\n" + source), f => f.Severity == 1);
}
