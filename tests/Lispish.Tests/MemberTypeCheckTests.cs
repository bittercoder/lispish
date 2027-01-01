using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check and the editor say of the bodies of the members of records, unions and classes.</summary>
[LooseByDefault]
public sealed class MemberTypeCheckTests
{
    private const string Nap = "(defn nap [(seconds :type Integer)] seconds)\n";

    private const string Book = "(defrecord book [(title :type String)])\n";

    private static List<string> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///members.lsp", source)
            .Where(f => f.Severity <= 2).Select(f => f.Message)
    ];

    [Theory]
    [InlineData("(defrecord r [a]\n(:members (method M [this] void (nap \"x\"))))")]
    [InlineData("(defrecord r [(a :type String)]\n(:members (method M [this] void (nap (:a this)))))")]
    [InlineData("(defunion u (c x) (:members (method M [this (s string)] void (nap s))))")]
    [InlineData("(defclass C (method M [this (s string)] void (nap s)))")]
    [InlineData("(defclass C (constructor [this (s string)] (nap s)))")]
    [InlineData("(defclass C (static M [(s string)] int (nap s)))")]
    [InlineData("(defclass C (property Name string)\n(method M [this] void (nap (.Name this))))")]
    [InlineData("(defclass C (field Name string)\n(method M [this] void (nap this.Name)))")]
    [InlineData("(defclass C (property Name string\n(set [this value] (nap value))))")]
    [InlineData("(defclass C (property Name string (get [this] (nap \"x\") \"a\")))")]
    [InlineData("(defclass C (:implements System.IDisposable (Dispose [this] (nap \"x\"))))")]
    [InlineData("(defn f [] (reify (:implements System.IDisposable (Dispose [this] (nap \"x\")))))")]
    [InlineData("(defprotocol P (area [s]))\n(extend String P (area [s] (nap s)))")]
    [InlineData("(defclass C (method M [this] bool 5))")]
    [InlineData("(defclass C (method M [this] int \"a\"))")]
    [InlineData("(defclass C (method M [this] string 1.5))")]
    [InlineData("(defclass C (method M [this] bool [1]))")]
    [InlineData("(reify (property Name string) (method M [this] void (nap (.Name this))))")]
    [InlineData("(defclass C (method M [this] int nil))")]
    [InlineData("(defclass C (method M [this] bool nil))")]
    [InlineData("(defclass C (method M [this] Integer nil))")]
    [InlineData("(defclass C (method M [this] System.DateTime nil))")]
    [InlineData("(defclass C (static M [] System.Threading.Tasks.Task<int> nil))")]
    [InlineData("(println (:base (book \"x\")))\n(defrecord book [title])")]
    public void A_wrong_value_in_a_member_is_found(string source) => Assert.Single(Found(Nap + source));

    [Fact]
    public void A_record_has_only_its_own_fields_within_its_members() =>
        Assert.Equal("this is a book", Assert.Single(Found(
            "(defrecord book [title]\n(:members (method M [this] void (println (:pages this)))))")));

    [Theory]
    [InlineData("(defrecord r [(a :type Integer)]\n(:members (method M [this] int (nap (:a this)))))")]
    [InlineData("(defclass C (method M [this (n int)] int (nap n)))")]
    [InlineData("(defclass C (method M [this] double 2) (method N [this] string nil) (method O [this] void (nap 1)))")]
    [InlineData("(defclass C (method nap [this (s string)] void s))")]
    [InlineData("(defclass C (method M [this] System.Nullable<int> nil) (method N [this] object nil))")]
    [InlineData("(defclass C (static M [] System.Threading.Tasks.Task nil) (static N [] System.Threading.Tasks.ValueTask nil) (static O [] System.Threading.Tasks.Task<string> nil))")]
    [InlineData("(defclass C (static M [] System.Threading.Tasks.Task \"x\"))")]
    [InlineData("(defprotocol P (nap2 [s]))\n(extend Integer P (nap2 [s] (nap s)))")]
    [InlineData("(defclass B (constructor [this (b book)] nil))\n(defclass C (:extends B) (constructor [this (b book)] (:base b)))")]
    [InlineData("(defclass C (property Name string) (method M [this (o C)] void (println (.Name o) this)))")]
    public void Nothing_is_said_of_a_member_that_is_right(string source) => Assert.Empty(Found(Nap + Book + source));

    [Fact]
    public void A_nested_key_that_another_type_of_an_and_has_is_not_unknown() => Assert.Empty(Found(
        "(defn f [(a :type (and {:a {:x Integer}} (where {:a {:y Integer}} (fn [v] true) \"d\")))] a)\n(f {:a {:x 1 :y 2}})"));

    [Theory]
    [InlineData("(defn f [(a :type (and {:a Integer} (or {:b Integer} {:c Integer})))] a)\n(f {:a 1 :b 2})")]
    [InlineData("(defn f [(a :type (and {:a Integer} (or {:b Integer} {:c String})))] a)\n(f {:a 1 :c \"s\"})")]
    public void A_key_that_a_union_within_an_and_may_have_is_not_unknown(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(definterface Named (Name [this] string))\n(defclass C (:implements Named (ToString [this] 5)))")]
    [InlineData("(import (System.IO StringWriter))\n(defclass C (:extends StringWriter (ToString [this] 5)))")]
    public void What_a_base_class_gives_is_asked_of_a_member(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("(defclass C ())")]
    [InlineData("(defclass C (:implements System.IDisposable ()))")]
    [InlineData("(reify ())")]
    [InlineData("(defrecord r [a] ())")]
    [InlineData("(defunion u (c x) ())")]
    [InlineData("(defrecord)")]
    [InlineData("(extend)")]
    public void A_half_written_member_does_not_stop_the_check(string source) => Found(source);

    [Fact]
    public void An_accessor_is_no_call_of_the_function_by_its_name() =>
        Assert.Empty(Found("(defclass C (event Changed System.EventHandler (add [this h] nil) (remove [this h] 1)))"));

    [Fact]
    public void Strict_mode_asks_the_same_of_a_member_body() =>
        Assert.Contains(Found("(language :types :strict)\n" + Nap + "(defclass C (method M [this x] void (nap x)))"),
            m => m == "the type of x is unknown until it runs");
}
