using Lispish.LanguageServer;
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DecimalTypeTests
{
    private const string Share = "(defn share [(total :type Decimal) (n :type Decimal)] :returns Decimal (/ total n)) ";

    private const string FromJson = "(defrecord P [(x :type Decimal) (y :type (or Decimal String)) (z :type (or Decimal nil)) "
        + "(w :type (List Decimal)) (v :type (or Decimal String))]) "
        + "(def json (System.Text.Json.JsonSerializer:Serialize (cast object (P 2M 3M 4M (list 5M) 1.5M)))) "
        + "(def p (System.Text.Json.JsonSerializer:Deserialize<P> json)) ";

    [Theory]
    [InlineData("(matches? Decimal 1)", "false")]
    [InlineData("(matches? Decimal 1M)", "true")]
    [InlineData("(matches? Decimal (decimal 1))", "true")]
    [InlineData("(matches? System.Decimal 1)", "false")]
    [InlineData("(matches? decimal 1b)", "false")]
    [InlineData("(matches? (List Decimal) (list 1M 2))", "false")]
    [InlineData("(matches? (or Decimal nil) nil)", "true")]
    public void Only_a_decimal_is_a_Decimal(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData(Share + "(share 10 4)")]
    [InlineData("(defn one [] :returns Decimal 1) (one)")]
    [InlineData("(defrecord P [(x :type Decimal)]) (P 1)")]
    [InlineData("(defrecord P :struct [(x :type Decimal)]) (P 1)")]
    [InlineData("(deftype Metres :distinct Decimal) (Metres 1)")]
    public void An_integer_is_converted_in_both_modes_and_when_run(string source)
    {
        foreach (var mode in (string[])["loose", "strict"])
            Assert.DoesNotContain(new Checker(() => new Evaluator()).CheckText($"(language :types :{mode})\n{source}"),
                f => f.Severity == 1);
        Eval(source);
    }

    [Theory]
    [InlineData(Share + "(share 10.0 4)")]
    [InlineData("(def (x :type Decimal) 1)")]
    public void What_has_no_conversion_is_refused_in_both_modes_and_when_run(string source)
    {
        foreach (var mode in (string[])["loose", "strict"])
            Assert.Contains(new Checker(() => new Evaluator()).CheckText($"(language :types :{mode})\n{source}"),
                f => f.Severity == 1);
        Assert.Throws<EvalException>(() => Eval(source));
    }

    [Theory]
    [InlineData("(defclass C (method M [this] decimal 2)) (println (.M (new C)))")]
    [InlineData("(defclass C (property P decimal)) (def c (new C)) (set! (.P c) 3)")]
    [InlineData("(def d (new System.Collections.Generic.Dictionary<string,decimal>)) (.Add d \"a\" 1) (put! d \"b\" 2)")]
    [InlineData("(def l (new System.Collections.Generic.List<decimal>)) (.Add l 1) (set! (.Item l 0) 3)")]
    public void What_dotnet_converts_is_not_reported(string source)
    {
        Assert.DoesNotContain(new Checker(() => new Evaluator()).CheckText("(language :types :loose)\n" + source),
            f => f.Severity == 1);
        Eval(source);
    }

    [Theory]
    [InlineData("(defclass C (method M [this] decimal 1.5)) (.M (new C))")]
    [InlineData("(def l (new System.Collections.Generic.List<decimal>)) (.Add l 1.5)")]
    public void What_dotnet_refuses_is_reported(string source)
    {
        Assert.Contains(new Checker(() => new Evaluator()).CheckText("(language :types :loose)\n" + source), f => f.Severity == 1);
        Assert.ThrowsAny<Exception>(() => Eval(source));
    }

    [Theory]
    [InlineData(Share + "(share 10M 4M)", "2.5M")]
    [InlineData("(System.Math.Round 2.5M)", "2M")]
    [InlineData(FromJson + "(list (:x p) (:y p) (:z p) (:w p) (:v p))", "(2M 3M 4M (5M) 1.5M)")]
    public void A_decimal_and_a_call_to_dotnet_still_work(string source, string expected) =>
        Assert.Equal(expected, Eval(source));
}
