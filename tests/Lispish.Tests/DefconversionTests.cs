using Lispish.LanguageServer;
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DefconversionTests
{
    private const string Temperatures =
        "(defrecord Celsius [(degrees :type Double)]) (defrecord Fahrenheit [(degrees :type Double)]) " +
        "(defconversion [(c :type Celsius)] :returns Fahrenheit (Fahrenheit (+ 32.0 (* 1.8 (:degrees c))))) " +
        "(defn forecast [(t :type Fahrenheit)] :returns Double (:degrees t)) ";

    private const string Money =
        "(defrecord Money [(amount :type Integer)]) " +
        "(defconversion :explicit [(n :type Integer)] :returns Money (println \"x\") (Money n)) " +
        "(defn total [(m :type Money)] :returns Integer (:amount m)) " +
        "(defn pay [(m :type Money :accepts Integer)] :returns Integer (:amount m)) ";

    private const string Shapes =
        "(defunion Shape (Circle (r :type Double)) (Square (s :type Double))) " +
        "(defconversion [(s :type Shape)] :returns Double 1.5) (defn twice [(x :type Double)] :returns Double (* x 2.0)) ";

    [Theory]
    [InlineData(Temperatures + "(forecast (Celsius 20.0))", "68.0")]
    [InlineData(Temperatures + "(defn f [(c :type Celsius)] :returns Double (forecast c)) (f (Celsius 100.0))", "212.0")]
    [InlineData(Temperatures + "(:degrees (cast Fahrenheit (Celsius 0.0)))", "32.0")]
    [InlineData(Temperatures + "(defrecord R [(t :type Fahrenheit)]) (:degrees (:t (R (Celsius 0.0))))", "32.0")]
    [InlineData(Temperatures + "(defn f [(c :type Celsius)] :returns Fahrenheit c) (:degrees (f (Celsius 0.0)))", "32.0")]
    [InlineData(Money + "(pay 5)", "5")]
    [InlineData(Money + "(:amount (cast Money 7))", "7")]
    [InlineData(Money + "(defn f [(n :type Integer)] :returns Integer (pay n)) (f 3)", "3")]
    [InlineData(Shapes + "(twice (Circle 1.0))", "3.0")]
    [InlineData(Shapes + "(defn f [(c :type Circle)] :returns Double (twice c)) (f (Circle 1.0))", "3.0")]
    [InlineData(Shapes + "(cast Double (Square 2.0))", "1.5")]
    [InlineData("(defrecord C [(d :type Double)]) (defconversion [(n :type Integer)] :returns C (C (double n))) "
        + "(defn f [(c :type C)] :returns Double (:d c)) (f 5)", "5.0")]
    [InlineData("(defrecord C [(d :type Double)]) (defconversion [(c :type C)] :returns Double (:d c)) "
        + "(defn f [(x :type (or Double String))] x) (f (C 2.0))", "2.0")]
    public void A_conversion_is_used_and_strict_mode_allows_it(string source, string expected)
    {
        Assert.Equal(expected, Eval(source));
        Assert.DoesNotContain(Check(source), f => f.Severity <= 2);
    }

    [Theory]
    [InlineData(Temperatures + "(defn f [(s :type String)] :returns Double (forecast s))")]
    [InlineData(Temperatures + "(defrecord K [(d :type Double)]) (defn f [(k :type K)] :returns Double (forecast k))")]
    [InlineData(Money + "(defn f [(n :type Integer)] :returns Integer (total n))")]
    [InlineData(Money + "(total 5)")]
    [InlineData(Temperatures + "(defn f [(t :type Fahrenheit :strict true)] t) (defn g [(c :type Celsius)] :returns Fahrenheit (f c))")]
    public void Strict_mode_reports_what_has_no_implicit_conversion(string source) =>
        Assert.Contains(Check(source), f => f.Severity == 1);

    [Theory]
    [InlineData(Money + "(total 5)", "must be Money")]
    [InlineData(Temperatures + "(defn f [(t :type Fahrenheit :strict true)] t) (f (Celsius 1.0))", "does not convert")]
    [InlineData(Shapes + "(defrecord C [(d :type Double)]) (defconversion [(c :type C)] :returns String \"c\") "
        + "(defn f [(x :type (or Double String))] x) (defconversion [(c :type C)] :returns Double 1.0) (f (C 1.0))",
        "could become a Double or a String")]
    public void What_may_not_be_converted_is_an_error(string source, string said) =>
        Assert.Contains(said, Assert.Throws<EvalException>(() => Eval(source)).Message);

    [Theory]
    [InlineData("(defconversion [(c :type C)] :returns F c)", "does not convert")]
    [InlineData("(defconversion [(c :type C)] :returns F 1) (defconversion [(n :type Integer)] :returns F (F 1.0))", "does not convert")]
    public void What_a_conversion_gives_is_not_converted_again(string conversion, string said) =>
        Assert.Contains(said, Assert.Throws<EvalException>(() => Eval(
            "(defrecord C [(d :type Double)]) (defrecord F [(d :type Double)]) " + conversion
            + " (defn f [(x :type F)] x) (f (C 1.0))")).Message);

    [Fact]
    public void The_same_conversion_may_be_run_again()
    {
        const string Conversion = "(defconversion [(c :type Celsius)] :returns Double (:degrees c)) ";
        Assert.Equal("1.0", Eval("(defrecord Celsius [(degrees :type Double)]) " + Conversion + Conversion
            + "(cast Double (Celsius 1.0))"));
    }

    [Fact]
    public void A_conversion_in_a_required_module_is_used()
    {
        var folder = Directory.CreateTempSubdirectory("lispish-conversion");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "money.lsp"), """
                (module money (export Money total))
                (defrecord Money [(amount :type Integer)])
                (defconversion [(n :type Integer)] :returns Money (Money n))
                (defn total [(m :type Money)] :returns Integer (:amount m))
                """);
            var main = Path.Combine(folder.FullName, "main.lsp");
            File.WriteAllText(main, """
                (language :types :strict)
                (require "money.lsp" :refer (total))
                (defn f [(n :type Integer)] :returns Integer (total n))
                (f 5)
                """);
            var output = new StringWriter();
            Assert.Equal(0, Lispish.Check.Run(main, output, output));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private const string Ids =
        "(defrecord Id [(value :type Integer)]) " +
        "(defconversion :explicit [(n :type Integer)] :returns Id (println \"x\") (Id n)) " +
        "(defn find-user [(id :type Id :accepts Integer)] id) " +
        "(defrecord Row [(id :type Id :accepts Integer)]) ";

    [Theory]
    [InlineData("(find-user n)")]
    [InlineData("(Row n)")]
    [InlineData("(cast Id n)")]
    public void A_conversion_that_may_run_counts_as_an_effect(string call)
    {
        var source = Ids + $"(defn get-it [(n :type Integer)] (declare pure) {call}) ";
        Assert.Contains("declared pure", Assert.Throws<EvalException>(() => Eval(source)).Message);
        Assert.Equal(":effects", Eval(Ids + $"(defn get-it [(n :type Integer)] {call}) (:effect (effect-of get-it))"));
    }

    [Theory]
    [InlineData("(defrecord Id [(v :type Integer)]) (defn f [(id :type Id :accepts Integer)] id)")]
    [InlineData("(defrecord Id [(v :type Integer)]) (defrecord Row [(id :type Id :accepts Integer)])")]
    [InlineData("(defn f [(x :type Double :accepts Boolean)] x)")]
    public void Accepts_with_no_conversion_is_reported_before_running(string source)
    {
        Assert.Contains(Check(source), f => f.Severity == 1 && f.Detail?.Contains("has no conversion from") == true);
        Assert.Contains("has no conversion from", Assert.Throws<EvalException>(() => Eval(source)).Message);
    }

    [Fact]
    public void A_conversion_of_another_modules_type_of_the_same_name_is_not_used()
    {
        var folder = Directory.CreateTempSubdirectory("lispish-conversion");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "lib.lsp"), """
                (module lib (export forecast))
                (defrecord Celsius [(degrees :type Double)])
                (defrecord Fahrenheit [(degrees :type Double)])
                (defconversion [(c :type Celsius)] :returns Fahrenheit (Fahrenheit (:degrees c)))
                (defn forecast [(t :type Fahrenheit)] (:degrees t))
                """);
            var main = Path.Combine(folder.FullName, "main.lsp");
            File.WriteAllText(main, """
                (language :types :strict)
                (require "lib.lsp" :as lib)
                (defrecord Celsius [(degrees :type Double)])
                (defn g [(c :type Celsius)] (lib/forecast c))
                """);
            var output = new StringWriter();
            Assert.Equal(1, Lispish.Check.Run(main, output, output));
            Assert.Contains("t must be Fahrenheit, but was given c", output.ToString());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void A_changed_conversion_entered_again_replaces_the_first()
    {
        var output = new StringWriter();
        Repl.Run(new StringReader("""
            (defrecord C [(d :type Integer)])
            (defrecord F [(d :type Integer)])
            (defconversion [(c :type C)] :returns F (F (:d c)))
            (defconversion [(c :type C)] :returns F (F (+ 40 (:d c))))
            (:d (cast F (C 2)))
            """), output);
        Assert.Contains("42", output.ToString());
        Assert.DoesNotContain("already", output.ToString());
    }

    [Theory]
    [InlineData("(defrecord Id [(v :type String)]) (defconversion :explicit [(u :type String)] :returns Id (Id u)) "
        + "(defn f [(id :type Id :accepts System.String)] id)")]
    [InlineData("(defrecord Id [(v :type Integer)]) (do (defconversion :explicit [(n :type Integer)] :returns Id (Id n))) "
        + "(defn f [(id :type Id :accepts Integer)] id)")]
    public void Check_does_not_report_a_conversion_that_running_finds(string source)
    {
        Eval(source);
        Assert.DoesNotContain(Check(source), f => f.Severity <= 2);
    }

    [Fact]
    public void A_keyword_that_names_an_enum_member_is_reported_where_the_parameter_converts_nothing()
    {
        const string Source = "(defenum Color :red :green) (defn f [(c :type Color :strict true)] c) (f :red)";
        Assert.Contains(Check(Source), f => f.Severity == 1);
        Assert.Contains("does not convert", Assert.Throws<EvalException>(() => Eval(Source)).Message);
    }

    [Theory]
    [InlineData("(defmacro m [] `(defconversion :explicit)) (m)")]
    [InlineData("(defmacro m [] `(defconversion)) (m)")]
    public void Check_survives_a_conversion_with_parts_missing(string source) => Assert.NotNull(Check(source).ToList());

    private const string Wrapper =
        "(defrecord M [(a :type Integer)]) (defconversion [(n :type Integer)] :returns M (M n)) ";

    [Theory]
    [InlineData("(defn f [(x :type (or M Integer) :strict true)] x) (f 5)")]
    [InlineData("(defn f [(x :type (or M Integer) :filter [:exact])] x) (f 5)")]
    public void A_literal_that_fits_is_not_taken_to_be_converted(string source)
    {
        Assert.Equal("5", Eval(Wrapper + source));
        Assert.DoesNotContain(Check(Wrapper + source), f => f.Severity == 1);
    }

    [Fact]
    public void A_literal_that_only_converts_is_still_reported_where_nothing_is_converted()
    {
        const string Source = Wrapper + "(defn f [(x :type (or M String) :strict true)] x) (f 5)";
        Assert.Contains(Check(Source), f => f.Severity == 1);
        Assert.Contains("does not convert", Assert.Throws<EvalException>(() => Eval(Source)).Message);
    }

    [Theory]
    [InlineData("(or Decimal M)")]
    [InlineData("(or M Decimal)")]
    public void A_conversion_of_your_own_comes_before_a_cast_to_another_choice(string type)
    {
        var source = "(defrecord M [(a :type Double)]) (defconversion :explicit [(n :type Double)] :returns M (M n)) "
            + $"(defn f [(x :type {type} :accepts Double)] (type-of x)) (f 1.5)";
        Assert.Equal("M", Eval(source));
        Assert.DoesNotContain(Check(source), f => f.Severity <= 2);
    }

    [Fact]
    public void Accepts_reads_a_type_with_items_as_one_type()
    {
        const string Source = "(defn f [(x :type Double :accepts (Vector Integer))] x)";
        const string Said = "has no conversion from (Vector Integer) to Double";
        Assert.Contains(Check(Source), f => f.Severity == 1 && f.Detail?.Contains(Said) == true);
        Assert.Contains(Said, Assert.Throws<EvalException>(() => Eval(Source)).Message);
    }

    private static IEnumerable<Finding> Check(string source) =>
        new Checker(() => new Evaluator()).CheckText("(language :types :strict)\n" + source);
}
