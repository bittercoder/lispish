using Lispish.LanguageServer;
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class ImplicitConversionTests
{
    private const string Area = "(defn area [(w :type Double) (h :type Double)] :returns Double (/ w h)) ";

    [Theory]
    [InlineData(Area + "(area 1 4)", "0.25")]
    [InlineData(Area + "(apply area [1 4])", "0.25")]
    [InlineData(Area + "(defn f [(n :type Integer)] (area n 4)) (f 1)", "0.25")]
    [InlineData("(defn f [(x :type Double)] x) (map f [1 2])", "(1.0 2.0)")]
    [InlineData("(defn f [&key (x :type Double)] x) (f :x 4)", "4.0")]
    [InlineData("(defn f [& (r :type Double)] r) (f 1 2)", "(1.0 2.0)")]
    [InlineData("(defn f [(x :type (or Double nil))] x) (f 1)", "1.0")]
    [InlineData("(defn f [(x :type (or Double String))] x) (f 1)", "1.0")]
    [InlineData("(defn f [(x :type (or Integer Double))] x) (f 1)", "1")]
    [InlineData("(defn f [(x :type Double)] x) (f (cast Single 1.5))", "1.5")]
    [InlineData("(defn f [(x :type Double) (n :type Integer)] (if (= n 0) x (recur n (- n 1)))) (f 0 2)", "1.0")]
    [InlineData("(defn f [(n :type Integer)] :returns Double n) (f 2)", "2.0")]
    [InlineData("(defrecord P [(x :type Double)]) (:x (with (P 1.5) :x 2))", "2.0")]
    [InlineData("(defn f [(d :type System.DateTimeOffset)] d.Year) (f (new System.DateTime 2027 1 1))", "2027")]
    [InlineData("(defn f [(n :type System.Xml.Linq.XName)] n.LocalName) (f \"tag\")", "\"tag\"")]
    [InlineData("(defn f [(i :type System.Index)] i.Value) (defn g [(n :type Integer)] (f n)) (g 3)", "3")]
    [InlineData("(defn f [(x :type (or (where Double (fn [v] (< v 0.0)) \"low\") (where Double (fn [v] (> v 10.0)) \"high\")))] x) (f 20)", "20.0")]
    [InlineData("(defn f [&key (on true) (x :type Double)] (declare (limit x [1.0 2.0] :when on true)) x) (f :x 1)", "1.0")]
    // A call or record that keeps a container's type looks at every argument first, and converts there too.
    [InlineData("(defn f [(a :type (Atom Integer)) (x :type Double)] x) (f (atom 1) 4)", "4.0")]
    [InlineData("(defrecord P [(a :type (Atom Integer)) (x :type Double)]) (:x (P (atom 1) 4))", "4.0")]
    public void What_csharp_would_convert_arrives_converted_and_strict_mode_allows_it(string source, string expected)
    {
        Assert.Equal(expected, Eval(source));
        Assert.DoesNotContain(Check(source), f => f.Message.Contains("must be") || f.Message.Contains("takes a"));
    }

    [Theory]
    [InlineData(Area + "(area 9007199254740993 1)", "has no exact Double")]
    [InlineData("(defn f [(x :type (or Double Decimal))] x) (f 1)", "could become a Double or a Decimal")]
    [InlineData("(defn f [(x :type (List Double))] x) (f (list 1))", "must be Double")]
    [InlineData(Area + "(defn g [(s :type String)] (area s 1)) (g \"a\")", "must be Double")]
    [InlineData("(defn f [(x :type Double)] x) (def (y :type Double) 1.0) (set! y 1)", "Double")]
    [InlineData("(defn f [(x :type Double)] (set! x 1) x) (f 1.0)", "Double")]
    [InlineData("(defn f [(x :type Double)] x) (expect Double 1)", "Double")]
    [InlineData("(defn f [(n :type System.Xml.Linq.XName)] n) (f \"two words\")", "could not convert")]
    public void What_cannot_be_converted_is_an_error(string source, string said) =>
        Assert.Contains(said, Assert.Throws<EvalException>(() => Eval(source)).Message);

    [Theory]
    [InlineData(Area + "(area 9007199254740993 1)")]
    [InlineData("(defn f [(x :type Double)] x) (defn g [(s :type String)] (f s))")]
    [InlineData("(defn f [(x :type (or Double Decimal))] x) (defn g [(n :type Integer)] (f n))")]
    [InlineData("(defn f [(x :type (List Double))] x) (defn g [(n :type (List Integer))] (f n))")]
    [InlineData("(def (y :type Double) 1.0) (defn g [(n :type Integer)] (set! y n) n)")]
    public void Strict_mode_reports_what_has_no_conversion(string source) =>
        Assert.Contains(Check(source), f => f.Severity == 1);

    private static IEnumerable<Finding> Check(string source) =>
        new Checker(() => new Evaluator()).CheckText("(language :types :strict)\n" + source);
}
