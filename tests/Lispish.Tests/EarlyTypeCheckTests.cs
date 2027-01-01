using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check and the editor say of values that declared types refuse, before anything runs.</summary>
[LooseByDefault]
public sealed class EarlyTypeCheckTests
{
    private const string Sleep = "(defn nap [(seconds :type Integer)] seconds)\n";

    private const string Paint =
        "(defenum Colour (:red \"stop\") :sea-green)\n(defn paint [(colour :type Colour)] colour)\n";

    private static List<Diagnostic> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code is "wrong-type" or "unknown-type").Select(f => f.Whole!)
    ];

    private static Diagnostic Ran(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(source)).Diagnostic;
    }

    [Theory]
    [InlineData(Sleep + "(nap \"ten\")")]
    [InlineData(Paint + "(paint :gren)")]
    [InlineData(Paint + "(paint 3)")]
    [InlineData("(defn show [&key (size 1 :type Integer)] size)\n(show :size \"big\")")]
    [InlineData("(defn show [(theme :type (one-of :light :dark))] theme)\n(show :lihgt)")]
    [InlineData("(defn show [a & (more :type String)] a)\n(show 1 \"a\" 2)")]
    [InlineData("(def show (fn [(n :type Integer)] n))\n(show nil)")]
    [InlineData("(defrecord Order [id])\n(defn ship [(o :type Order)] o)\n(ship 1)")]
    [InlineData("(def (port :type Integer) \"80\")")]
    [InlineData("(defn f [&optional (n \"x\" :type Integer)] n)\n(f)")]
    [InlineData("(sharing-check :stict)")]
    [InlineData("(defn f [(n :type Strin)] n)")]
    [InlineData("(defn f [(n :type (List Itneger))] n)")]
    [InlineData("(defn f [x] (expect Flow x))\n(f 1)")]
    [InlineData("(defn f [x] (expect (List Itneger) x))\n(f 1)")]
    [InlineData("(matches? Flow 1)")]
    [InlineData("(explain Flow 1)")]
    [InlineData("(fits? Integer Flow)")]
    [InlineData("(defn f<T> [(x :type T)] (expect T x))\n(f 1)")]
    [InlineData("(cast Nope 1)")]
    [InlineData("(as Nope 1)")]
    [InlineData("(cast Integer 1)")]
    [InlineData("(cast List<Nope> 1)")]
    [InlineData("(defclass Box (method Get [this (v Object)] Object (cast Nope v)))\n(.Get (new Box) 1)")]
    public void Check_says_what_running_says(string source)
    {
        var ran = Ran(source);
        var found = Assert.Single(Found(source));
        Assert.Equal(ran.Title, found.Title);
        Assert.Equal(ran.Primary?.Text, found.Primary?.Text);
        Assert.Equal(ran.Expected, found.Expected);
        Assert.Equal(ran.Hint, found.Hint);
    }

    [Theory]
    [InlineData("(def t (tref 0))\n(defn f [] :returns Integer (dosync (commute! t inc)))\n(f)")]
    [InlineData("(def t (tref 0))\n(defn f [] :returns Integer (dosync (let [x 1] (commute! t + x))))\n(f)")]
    [InlineData("(def a (agent 0))\n(defn-async f [] :returns nil (send a inc))\n(await (f))")]
    [InlineData("(def a (agent 0))\n(defn f [] :returns nil (send-off a inc))\n(f)")]
    [InlineData("(defn f [(p :type Pid)] :returns Integer (send p :go))")]
    [InlineData("(def (x :type (List Integer)) (map inc [1 2]))")]
    [InlineData("(defn g [] :returns Integer 1)\n(def (x :type String) (g))")]
    [InlineData("(defn f [] :returns String (self))")]
    [InlineData("(defn f [(s :type String)] s)\n(defn g [] (f (self)))")]
    [InlineData("(defn g [(a :type Agent)] :returns String a)")]
    [InlineData("(defn f [(n :type Integer)] n)\n(defn g [(a :type Agent)] (f a))")]
    [InlineData("(defn g [] :returns Integer (send (agent 0) inc))")]
    [InlineData("(defn g [(c :type Chan)] :returns String c)")]
    public void Check_says_a_value_is_of_the_wrong_type(string source) =>
        Assert.Equal("Wrong type", Assert.Single(Found(source)).Title);

    [Theory]
    [InlineData("(def a (agent 0))\n(defn f [] :returns Agent (send a inc))")]
    [InlineData("(defn f [(p :type Pid)] :returns Keyword (send p :go))")]
    [InlineData("(defn f [p] :returns nil (send p :go))")]
    [InlineData("(def t (tref 0))\n(defn f [] :returns nil (dosync (commute! t inc)))")]
    [InlineData("(defn f<T> [(x :type T)] x)\n(defn g [x] (expect (List Integer) x))")]
    [InlineData("(defrecord Flow [x])\n(defn g [x] (expect Flow x))")]
    [InlineData("(defn expect [t x] x)\n(expect Flow 1)")]
    [InlineData("(defmacro m [t x] `(expect ~t ~x))\n(m Integer 1)")]
    [InlineData("(deftype Port Integer)\n(defn ok? [t x] (matches? t x))\n(ok? Port 1)")]
    [InlineData("(deftype Port Integer)\n(let [t Port] (expect (List t) (list 1)))")]
    [InlineData("(require lispish.testing :refer :all)\n(deftest t (is (throws? (expect Flow 1))))")]
    [InlineData("(defn f [] :returns nil (dosync :isolation :snapshot nil))")]
    [InlineData("(def (x :type (Seq Integer)) (map inc [1 2]))")]
    [InlineData("(def (x :type Object) (self))")]
    [InlineData("(defn f [(p :type Pid)] :returns Pid p)\n(defn g [] (f (self)))")]
    [InlineData("(defn g [(a :type Agent)] :returns (or Atom Agent) a)")]
    [InlineData("(cast int \"1\")")]
    [InlineData("(defn f [e] (as NoMatchingClause e))")]
    [InlineData("(load \"helpers.lsp\")\n(defn f [x] (as StringBuilder x))")]
    [InlineData("(defn n [] :returns Integer 1)\n(defn s [] :returns String \"a\")\n(def (x :type Integer) (n))\n(def (x :type String) (s))")]
    [InlineData("(import System.Text.StringBuilder)\n(defn f [x] (as StringBuilder x))")]
    [InlineData("(defn f [x] (cast System.Collections.Generic.List<int> x))")]
    [InlineData("(defclass Box (method Get<T> [this (v Object)] T (cast T v)))")]
    [InlineData("(defrecord P [x])\n(defn f [v] (as P v))")]
    public void Check_takes_what_running_does(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(import System.DayOfWeek)\n(defn on [(day :type DayOfWeek)] day)\n(on :monday)")]
    [InlineData(Paint + "(paint :sea-green)")]
    [InlineData("(defn show [(theme :type (suggest :light :dark))] theme)\n(show :lihgt)")]
    [InlineData(Sleep + "(defn f [nap] (nap \"x\"))")]
    [InlineData(Sleep + "(let [nap identity] (nap \"x\"))")]
    [InlineData(Sleep + "(defn nap [s] s)\n(nap \"x\")")]
    [InlineData(Sleep + "(defn f [(n :type Number)] (nap n))")]
    [InlineData("(mystery-nap \"x\")")]
    [InlineData("(defn g [(l :type List)] l)\n(defn f [& (xs :type Integer)] (g xs))")]
    [InlineData("(defmacro name-of [(s :type Symbol)] (str s))\n(def (title :type String) \"a\")\n(name-of title)")]
    [InlineData("(defn f [(x :type)] x)\n(f 1)")]
    [InlineData(Sleep + "(check (nap \"x\"))\n(infer (nap \"x\"))")]
    [InlineData("(defn f [(n :type System.Text.Widget)] n)")]
    [InlineData("(defunion Shape (Dot))\n(defn f [(s :type Shape) (r :type (or Shape nil))] s)\n(f (Dot) nil)")]
    [InlineData("(defn f [(n :type (where Integer even? \"even\"))] n)\n(f 3)")]
    public void Nothing_is_said_where_it_is_not_certain(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defenum C :DarkRed :green)\n(defn p [(x :type (Vector C))] x)\n(p [:dark-red])")]
    [InlineData("(defenum C :DarkRed)\n(defn f [(x :type C) &key y] (declare (require y :when x :dark-red)) x)")]
    [InlineData("(defenum C :DarkRed)\n(def (d :type C) :dark-red)\n(defn e [] :returns C :darkred)")]
    public void Any_spelling_of_an_enum_value_is_accepted_before_running(string source) => Assert.Empty(Found(source));

    [Fact]
    public void A_rule_on_an_enum_is_judged_before_running_however_a_call_spells_the_value() =>
        Assert.Equal(":y is missing", Assert.Single(Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp",
            "(defenum C :DarkRed)\n(defn f [(x :type C) &key y] (declare (require y :when x :DarkRed)) x)\n(f :darkred)"))
            .Whole!.Primary!.Text);

    [Theory]
    [InlineData(Sleep + "(map nap [\"x\"])")]
    [InlineData(Sleep + "(nap (identity \"1\"))")]
    [InlineData(Sleep + "(def x \"a\")\n(nap x)")]
    [InlineData(Sleep + "(defn f [&optional (n :type String)] (nap n))\n(nap")]
    public void What_can_be_worked_out_is_judged(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData(Sleep + "(defn f [(s :type String)] (nap s))", "nap: seconds must be Integer, but was given s, which is declared String")]
    [InlineData(Sleep + "(def (s :type String) \"a\")\n(nap s)", "nap: seconds must be Integer, but was given s, which is declared String")]
    [InlineData(Sleep + "(def g (fn [(s :type Keyword)] (nap s)))", "nap: seconds must be Integer, but was given s, which is declared Keyword")]
    public void A_name_of_a_declared_type_is_judged(string source, string message) =>
        Assert.Equal(message, Assert.Single(
            Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source),
            f => f.Code == "wrong-type").Whole!.Text);

    [Fact]
    public void A_near_value_is_offered_as_a_fix()
    {
        var finding = Assert.Single(Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Paint + "(paint :redd)"), f => f.Code == "wrong-type");
        Assert.Equal(":red", Assert.Single(Assert.Single(finding.Fixes).Edits).Text);
    }

    [Fact]
    public void A_misspelled_keyword_compared_with_an_enum_is_underlined_and_fixed()
    {
        var error = Ran("(import System.DayOfWeek)\n(= DayOfWeek:Monday :mondy)");
        Assert.Equal(21, error.Primary!.At.Column);
        Assert.Equal(":Monday", Assert.Single(Assert.Single(error.Fixes).Edits).Text);
    }
}
