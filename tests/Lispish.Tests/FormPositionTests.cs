using System.Text.RegularExpressions;
using Lispish;

namespace Lispish.Tests;

/// <summary>
/// The passes that walk code, macro expansion and what makes await work, go by what each special form's descriptor says
/// of its parts. Every evaluated position of every form is tried here: what is between « and » is written as it is, as an
/// await of it, and as a call of a macro that makes it.
/// </summary>
public partial class FormPositionTests
{
    private const string Setup = """
        (import Lispish.Tests.Awaitables :as A)
        (defmacro mac [v] v)
        (defrecord point [x])

        """;

    // The body of a function of x, which is 1. A form that takes an await in the position gives what it did without.
    public static TheoryData<string> Awaitable => new()
    {
        "(if «true» «1» «2»)",
        "(if «false» «1» «2»)",
        "(cond «false» 1 «true» «2»)",
        "(and «true» «false»)",
        "(or «false» «true»)",
        "(do «1» «2»)",
        "(if (= x 1) (recur «2») x)",
        "(let [a «1» b a] «b»)",
        "(def y «3») y",
        "(await (A:Ready «1»))",
        "(macroexpand-1 «'(list 1)»)",
        "(macroexpand «'(list 1)»)",
        "(macroexpand-all «'(list 1)»)",
        "(count (reflect System.String :limit «2»))",
        "(namespaces (identity «'System») :limit «1»)",
        "(types (identity «'System.Text») :limit «1»)",
        "(count (names :limit «1»))",
        "(.Length (new System.Text.StringBuilder «\"ab\"»))",
        "(.Length (new System.Text.StringBuilder (cast System.String «\"abc\"»)))",
        "(count (mutable-dict («1» «2»)))",
        "(count (mutable-dict (System.Object System.Object) («1» «2»)))",
        "(count (mutable-set «1» «2»))",
        "(def h (new Lispish.Tests.Holder)) (set! (.Number «h») «5») (.Number h)",
        "(def y 0) (set! y «5») y",
        "(def h (new Lispish.Tests.Holder)) (defn on [s e] nil) (add! (.Raised «h») «on») "
            + "(remove! (.Raised «h») «on») (.Raise h) 1",
        "(cast System.Int32 «1»)",
        "(as System.String «1»)",
        "(try «1» (finally «2»))",
        "(try (throw (new System.Exception «\"x\"»)) (catch System.Exception e «(.Message e)»))",
        "(try (throw (new System.Exception \"x\")) (catch System.Exception e :when «true» 3))",
        "(throw «(new System.Exception \"x\")»)",
        "(raise-error «\"boom\"»)",
        "(raise-error «\"boom\"» :title «\"T\"» :expected «\"a\"» :actual «3» :label «\"l\"» :hint «\"h\"»)",
        "(raise-error \"bad\" :blame x :expected «\"a\"»)",
        "(raise-error «\"bad\"» :blame x :fix «\"2\"» :fixes nil :fix-title «\"f\"» :confidence «:certain» :item «0»)",
        "(raise-error \"boom\" :exception «(new System.Exception \"inner\")»)",
        "(raise-error «\"boom\"» :nothing 1)",
        "(check-on-error x false \"a number\" «2»)",
        "(check-on-error x «false» «\"a number\"» (raise-error «\"inner\"»))",
        "(check-on-error x «true» \"a number\" (raise-error \"inner\"))",
        "(using [r «(new System.IO.StringReader \"a\")»] «(.ReadLine r)»)",
        "(require «\"{file}\"» :as m :reload «true») m/one",
        "(defrecord r [a]) (defprotocol p (g [v])) (extend r «p» (g [v] 2)) (g (r 1))",
        "(.ToString (reify (:extends System.Exception (:args «\"m\"») (ToString [this] (.Message this)))))",
    };

    // Where an await cannot be, and what is said.
    public static TheoryData<string, string> NotAwaitable => new()
    {
        { "(dosync «1» «2»)", "dosync: a transaction cannot wait" },
        { "`(1 ~«2»)", "await is not supported inside quasiquote yet" },
        { "(unquote «2»)", "await is not supported inside unquote yet" },
        { "(unquote-splicing «2»)", "await is not supported inside unquote-splicing yet" },
        { "(defclass C (:meta (System.Obsolete «\"x\"»)))", "await is not supported inside defclass yet" },
        { "(definterface I (:meta (System.Obsolete «\"x\"»)))", "await is not supported inside definterface yet" },
        { "(count (lazy-seq «(list 1)»))", "await can only be used in the body of defn-async" },
        { "((fn [] «1»))", "await can only be used in the body of defn-async" },
        { "((fn [&optional (a «1»)] a))", "await can only be used in the body of defn-async" },
        { "(defgeneric g [v]) (defmethod g [v] «1») (g 1)", "await can only be used in the body of defn-async" },
    };

    // Positions that are code, but where no await is of interest, so only a macro call is tried.
    public static TheoryData<string> OtherCode => new()
    {
        "(defmacro m [] «1»)",
        "(lambda () «1»)",
        "(async-lambda () «1»)",
        "(try 1 (catch (System.Exception :Message «\"x\"») e 2))",
        "(try 1 (catch (or System.ArgumentException (System.Exception :Message «\"x\"»)) e 2))",
        "(define (f) «1»)",
        "(def x «1»)",
        "(defn f [] «1»)",
        "(defn-async f [] «1»)",
        "(fn [] «1»)",
        "(fn-async [] «1»)",
        "(defn f [&key (k «1»)] k)",
        "(defclass C (method M [this] System.Object «1») (static S [] System.Object «1»))",
        "(defclass C (constructor [this] (:base «1») «2») (property P System.Object (get [this] «1»)))",
        "(defclass C (event E System.EventHandler (add [this h] «1») (remove [this h] «1»)))",
        "(defclass C (:implements System.IDisposable (Dispose [this] «1»)))",
        "(defclass C (:implements System.IDisposable (Dispose [this] 1) (Other [this] «2»)))",
        "(defclass C (:extends System.Object (ToString [this] \"a\") (GetHashCode [this] «1») (Third [this] «2»)))",
        "(defclass C (:extends System.Object (method ToString [this] System.String «\"c\"»)))",
        "(definterface I (M [this] System.Object «1») (property P System.Object (get [this] «1»)))",
        "(reify (:implements System.IDisposable (Dispose [this] «1»)))",
        "(defunion-types U System.String System.Int32 (:members (M [this] System.Object «1»)))",
        "(defclass C (method M [this] System.Threading.Tasks.Task<System.Object> (base .Equals this «1»)))",
        "(defclass C (event E System.EventHandler) (method M [this] System.Object (raise-event «this» E «this» nil)))",
    };

    // Written as they are, so a macro's name in them is no call of it.
    public static TheoryData<string> NotCode => new()
    {
        "'(mac 1)",
        "(defrecord r [mac other])",
        "(defexception E [mac])",
        "(import (System.Text mac))",
        "(require \"a.lsp\" :refer (mac x) :rename ((mac other)))",
        "(module m (export mac other))",
        "(needs mac other)",
        "(typeof (mac 1))",
        "(cast (mac 1) 2)",
        "(new (mac 1) 2)",
        "(defgeneric g [mac x])",
        "(defprotocol p (mac [x]))",
        "(reflect (mac 1))",
        "(raise-error \"x\" :blame (mac 1))",
    };

    [GeneratedRegex("«([^«»]*)»")]
    private static partial Regex Marked();

    private static string Written(string template, string wrapper) =>
        Marked().Replace(template, m => string.Format(wrapper, m.Groups[1].Value));

    private static async Task<string> Outcome(string source)
    {
        using var evaluator = new Evaluator();
        try
        {
            SExprBase result = NilValue.Instance;
            foreach (var expression in Parser.ParseAll(Setup + source)) result = evaluator.Eval(expression);
            var value = Assert.IsAssignableFrom<Task>(Assert.IsType<DotNetObject>(result).Value);
            await value;
            return Evaluator.ResultOf(value).ToSyntax();
        }
        catch (EvalException e)
        {
            return $"error: {e.Detail}";
        }
    }

    private static Task<string> InAsync(string body) => Outcome($"(defn-async f [x] {body}) (f 1)");

    [Theory]
    [MemberData(nameof(Awaitable))]
    public async Task AnAwaitThereGivesWhatTheValueWould(string template)
    {
        var folder = Directory.CreateTempSubdirectory("lispish-positions").FullName;
        var file = Path.Combine(folder, "m.lsp");
        File.WriteAllText(file, "(module m (export one))\n(def one 1)\n");
        try
        {
            template = template.Replace("{file}", file.Replace("\\", "/"));
            var plain = await InAsync(Written(template, "{0}"));
            var awaited = await InAsync(Written(template, "(await (A:Later {0}))"));
            Assert.Equal(plain, awaited);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(NotAwaitable))]
    public async Task AnAwaitThereIsRefused(string template, string message) =>
        Assert.StartsWith($"error: {message}", await InAsync(Written(template, "(await (A:Later {0}))")));

    [Theory]
    [MemberData(nameof(Awaitable))]
    [MemberData(nameof(OtherCode))]
    public void AMacroCallThereIsExpanded(string template) => ExpandsAll(template);

    [Theory]
    [MemberData(nameof(NotAwaitable))]
    public void AMacroCallWhereNothingCanWaitIsExpanded(string template, string message)
    {
        Assert.NotEmpty(message);
        // Templates are tried by MacroExpandTests, and a macro call inside unquote alone is not in a template.
        ExpandsAll(template);
    }

    [Theory]
    [MemberData(nameof(NotCode))]
    public void WhatIsNotCodeIsLeftAlone(string code)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defmacro mac [v & more] :expanded)");
        Assert.Equal(Parser.Parse(code).ToSyntax(), Expanded(evaluator, code));
    }

    private static string Expanded(Evaluator evaluator, string code) =>
        evaluator.Eval(new List(new Symbol("macroexpand-all"), new List(new Symbol("quote"), Parser.Parse(code))))
            .ToSyntax();

    private static void ExpandsAll(string template)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Setup);
        Assert.Equal(
            Parser.Parse($"(do {Written(template, "{0}")})").ToSyntax(),
            Expanded(evaluator, $"(do {Written(template, "(mac {0})")})"));
    }

    // Forms with nothing in them that is evaluated, so there is nothing to try.
    private static readonly string[] NoCode =
    [
        "quote", "defrecord", "defexception", "defprotocol", "modules", "typeof", "import", "module", "needs", "defenum", "deftype", "values-of", "expect", "matches?", "explain", "fits?", "check", "infer", "unknowns", "language", "strict", "strict-check", "declare",
        "defconstraint", "defconversion", "defmeta", "meta", "meta-of", "declare-dotnet", "declare-dotnet-assembly"
    ];

    [Fact]
    public void EverySpecialFormIsTried()
    {
        var tried = Awaitable.Select(row => row.Data)
            .Concat(NotAwaitable.Select(row => row.Data.Item1))
            .Concat(OtherCode.Select(row => row.Data))
            .ToList();
        var missing = Evaluator.SpecialForms
            .Where(name => !NoCode.Contains(name))
            .Where(name => !tried.Any(t => name == "quasiquote" ? t.Contains('`')
                : t.Contains($"({name} ") || t.Contains($"({name})")));
        Assert.Empty(missing);
    }
}
