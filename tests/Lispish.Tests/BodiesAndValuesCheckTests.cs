using Lispish.LanguageServer;

namespace Lispish.Tests;

public class BodiesAndValuesCheckTests
{
    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code is "wrong-type" or "wrong-arity")
    ];

    private const string Takes = "(defn twice [(n :type Integer)] (* 2 n))\n(defgeneric area [shape])\n";

    [Theory]
    [InlineData("(defmethod area [shape] (+ 1 \"a\"))")]
    [InlineData("(defmethod area [(s String)] (twice s))")]
    [InlineData("(defmethod area [(s String)] (set! s 1) s)")]
    [InlineData("(defmethod area [(s int)] (set! s \"a\") s)")]
    [InlineData("(defmethod area [(k keyword)] (set! k 5) k)")]
    [InlineData("(defunion U (a) (b)) (defclass E (method m [this (u U)] void (set! u 5)))")]
    [InlineData("(defunion U (a) (b)) (defclass E (property P U)) (def e (new E)) (set! (.P e) 5)")]
    [InlineData("(defenum color :red) (defclass E (property P color)) (def e (new E)) (set! (.P e) nil)")]
    [InlineData("(deftype R :distinct Integer) (defclass E (property P R)) (def e (new E)) (set! (.P e) nil)")]
    [InlineData("(defrecord R :struct [(x :type Integer)]) (defclass E (property P R)) (def e (new E)) (set! (.P e) nil)")]
    [InlineData("(defserver s (init [(n :type Integer)] (set! n \"a\") n))")]
    [InlineData("(defserver s (init [n] n) (tell :a state (twice \"a\") state))")]
    [InlineData("(defserver s (init [&optional (n \"a\" :type Integer)] n))")]
    public void The_body_of_a_method_is_checked(string method) => Assert.Single(Found(Takes + method));

    [Theory]
    [InlineData("(defmethod area [(n Number)] (twice 1))")]
    [InlineData("(defmethod area [(n nil)] n)")]
    [InlineData("(defmethod area [(s int)] (set! s 2) (twice s))")]
    [InlineData("(defrecord R [(x :type Integer)]) (defmethod area [(r R)] (:x r))")]
    [InlineData("(defunion U (a) (b)) (defclass E (property P U)) (def e (new E)) (set! (.P e) nil)")]
    [InlineData("(defrecord R [(x :type Integer)]) (defclass E (property P R)) (def e (new E)) (set! (.P e) nil)")]
    [InlineData("(defserver s (init [n] n) (call [:add a] state :when (> a 0) (reply a state)) (terminate why state (println why)))")]
    [InlineData("(language :types :strict) (defserver s (init [n] n) (call [:add x] state (reply (twice x) state)))")]
    public void A_method_that_may_run_is_not_reported(string method) => Assert.Empty(Found(Takes + method));

    [Theory]
    [InlineData("(init [n] (.Nope \"s\"))")]
    [InlineData("(init [n] n) (call [:add a] state (.Nope \"s\") state)")]
    [InlineData("(init [n] n) (tell :a state (let [m \"q\"] (.Nope m)) state)")]
    public void The_members_used_in_a_server_are_checked(string clauses) =>
        Assert.Single(Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", $"(defserver s {clauses})"),
            f => f.Message.Contains("Nope"));

    private const string Classes = """
        (defclass C
          (property D double)
          (property S string)
          (property Day System.DayOfWeek)
          (field N int)
          (method Go [this] void (set! (.N this) "x")))

        """;

    [Theory]
    [InlineData("(defclass E (property S string) (method Go [this] void (set! (.S this) 5)))")]
    [InlineData("(defclass E (property S string) (method Go [this] void (set! this.S 5)))")]
    [InlineData("(defclass E (property S string (get [this] \"\") (set [this value] (set! (.S this) 5))))")]
    [InlineData("(def c (new C))\n(set! (.D c) \"x\")")]
    [InlineData("(defn f [] (let [c (new C)] (set! (.D c) nil)))")]
    public void The_value_given_to_a_property_is_held_to_its_type(string code) =>
        Assert.Equal(2, Found(Classes + code).Count);

    [Theory]
    [InlineData("(def c (new C))\n(set! (.D c) 1)")]
    [InlineData("(def c (new C))\n(set! (.S c) nil)")]
    [InlineData("(def c (new C))\n(set! (.Day c) :Monday)")]
    [InlineData("(def c (new C))\n(set! (.Other c) \"x\")")]
    [InlineData("(defn f [c] (set! (.D c) \"x\"))")]
    public void A_value_that_the_property_may_take_is_not_reported(string code) => Assert.Single(Found(Classes + code));

    [Theory]
    [InlineData("(defn f [(c :type C)] (set! (.D c) \"x\"))")]
    [InlineData("(defn f [(c :type C)] (set! c.D \"x\"))")]
    [InlineData("(def f (fn [(c :type C)] (set! (.D c) \"x\")))")]
    [InlineData("(defclass E (method Go [this (c C)] void (set! (.D c) \"x\")))")]
    [InlineData("(defserver s (init [(c :type C)] (set! (.D c) \"x\") 1))")]
    public void A_property_of_a_parameter_of_a_class_is_held_to_its_type(string code) =>
        Assert.Equal(2, Found(Classes + code).Count);

    [Theory]
    [InlineData("(defn f [(c :type C)] (set! (.D c) 1))")]
    [InlineData("(defn f [(c :type C)] (set! (.S c) nil))")]
    [InlineData("(defn f [(c :type C) x] (set! c x) (set! (.D c) \"x\"))")]
    [InlineData("(defn f [& (cs :type C)] (set! (.D cs) \"x\"))")]
    [InlineData("(defclass E (:extends C) (property D string)) (defn f [(c :type C)] (set! (.D c) \"x\"))")]
    [InlineData("(defserver s (init [&key (kind :type)] (set! (.D kind) \"x\") 1))")]
    public void A_parameter_of_a_class_given_a_value_that_may_fit_is_not_reported(string code) =>
        Assert.Single(Found(Classes + code));

    [Theory]
    [InlineData("(defn once [(f :type (fn [Integer] Integer))] :returns Integer (f 1))\n(once (fn [(s :type String)] 1))", false)]
    [InlineData("(defn once [(f :type (fn [Integer] Integer))] :returns Integer (f 1))\n(defn g [(s :type String)] 1)\n(once g)", false)]
    [InlineData("(map (fn [(s :type String)] s) (list 1 2))", true)]
    public void Items_are_spoken_of_only_where_there_are_items(string code, bool items)
    {
        var found = Assert.Single(Found(code));
        var said = $"{found.Whole!.Primary!.Text} {found.Whole.Hint}";
        Assert.Equal(items, said.Contains("items") || said.Contains("each item"));
    }

    [Theory]
    [InlineData("(defn f<A> [(x :type A) (n :type Integer)] :returns A (cond (> n 1) x :else \"w\"))")]
    [InlineData("(defn f<A> [(x :type A) (u :type Integer)] :returns A (match u 1 x _ \"w\"))")]
    [InlineData("(defn f<A> [(x :type A) (u :type Integer)] :returns A (match u 1 x _ (do \"w\")))")]
    public void A_wrong_branch_of_cond_or_match_is_reported(string code) => Assert.Single(Found(code));

    [Theory]
    [InlineData("(defn f<A> [(x :type A)] :returns A (cond (string? x) \"w\" :else x))")]
    [InlineData("(defn f<A> [(x :type A)] :returns A (match x (s :when (string? x)) \"w\" _ x))")]
    [InlineData("(defn f<A> [(x :type A) y] :returns A (match y z (if true x z)))")]
    [InlineData("(defn f<A> [(x :type A) y] :returns A (match x _ y))")]
    [InlineData("(defn f<A> [(x :type A) (n :type Integer)] :returns A (cond (> n 1) x))")]
    public void A_branch_that_may_give_the_type_variable_is_not_reported(string code) => Assert.Empty(Found(code));

    [Theory]
    [InlineData("distinct", "(load \"shapes.lsp\")", 1)]
    [InlineData(":struct ", "(load \"shapes.lsp\")", 1)]
    [InlineData(":struct ", "(require \"shapes.lsp\")", 1)]
    [InlineData("", "(load \"shapes.lsp\")", 0)]
    [InlineData("", "(load \"shapes.lsp\")\n(require \"others.lsp\")", 0)]
    public void Nil_is_refused_by_a_property_of_a_struct_record_of_another_file(string kind, string loads, int reports)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(folder, "shapes.lsp"), kind == "distinct" ? "(deftype R :distinct Integer)\n" : $"(defrecord R {kind}[(x :type Integer)])\n");
        File.WriteAllText(Path.Combine(folder, "others.lsp"), "(module others (export R))\n(defrecord R :struct [(x :type Integer)])\n");
        File.WriteAllText(Path.Combine(folder, "main.lsp"),
            $"{loads}\n(defclass E (property P R))\n(def e (new E))\n(set! (.P e) nil)\n");

        var checker = new Checker(() => new Evaluator());
        checker.Folder(folder);

        var found = checker.Check(Path.Combine(folder, "main.lsp")).Findings;
        Assert.Equal(reports, found.Count(f => f.Code == "wrong-type"));
    }
}
