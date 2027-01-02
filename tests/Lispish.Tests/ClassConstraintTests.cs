using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary><c>:exact</c> and <c>:derived</c>, when a program runs and before it does.</summary>
[LooseByDefault]
public sealed class ClassConstraintTests
{
    private const string Classes =
        "(defclass Animal)\n(defclass Dog (:extends Animal))\n(defclass Puppy (:extends Dog))\n";

    private const string Strict = "(language :types :strict)\n";

    private static string Value(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Classes + code).ToSyntax();
    }

    private static string Fails(string code)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(Classes + code)).Detail;
    }

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", source).Where(f => f.Severity <= 1)
    ];

    [Theory]
    [InlineData("(matches? (Animal :exact) (new Animal))", "true")]
    [InlineData("(matches? (Animal :exact) (new Dog))", "false")]
    [InlineData("(matches? (Animal :derived) (new Animal))", "false")]
    [InlineData("(matches? (Animal :derived) (new Puppy))", "true")]
    [InlineData("(matches? (Animal :derived) nil)", "false")]
    [InlineData("(matches? (List (Animal :derived)) (list (new Dog) (new Animal)))", "false")]
    [InlineData("(deftype Pet (Animal :derived)) (match (new Dog) (Pet p) \"pet\" :else \"no\")", "\"pet\"")]
    [InlineData("(matches? (System.Exception :derived) (new System.ArgumentException))", "true")]
    [InlineData("(matches? (Object :derived) 1)", "true")]
    [InlineData("(matches? (Object :exact) 1)", "false")]
    public void A_class_is_taken_by_itself_or_by_what_derives_from_it(string code, string value) =>
        Assert.Equal(value, Value(code));

    [Theory]
    [InlineData("(defn f [(a :type (System.IO.Stream :exact))] a)", "no value is exactly a System.IO.Stream, which is abstract")]
    [InlineData("(defn f [(a :type (System.IO.Stream :derived))] a)", ":derived says nothing of System.IO.Stream, which is abstract")]
    [InlineData("(defn f [(a :type (System.IDisposable :exact))] a)", "no value is exactly a System.IDisposable, which is an interface")]
    [InlineData("(defn f [(a :type (System.IDisposable :derived))] a)", ":derived says nothing of System.IDisposable, which is an interface")]
    [InlineData("(defn f [(a :type (System.Text.StringBuilder :exact))] a)", ":exact says nothing of System.Text.StringBuilder, which is sealed")]
    [InlineData("(defn f [(a :type (System.Text.StringBuilder :derived))] a)", "nothing derives from System.Text.StringBuilder, which is sealed")]
    [InlineData("(defrecord R [x]) (defn f [(a :type (R :derived))] a)", "nothing derives from R, which is a record")]
    [InlineData("(defunion U (a) (b)) (defn f [(x :type (U :exact))] x)", ":exact is for a class, and U is a union")]
    [InlineData("(defn f [(a :type (Integer :exact))] a)", ":exact is for a class, and Integer is not one")]
    [InlineData("(deftype Small (Integer :max 3)) (defn f [(a :type (Small :exact))] a)", ":exact is for a class, and Small is not one")]
    [InlineData("(defn f [(a :type (Animal :exact :derived))] a)", "no value is both exact and derived")]
    public void A_type_that_says_nothing_or_takes_nothing_is_refused(string code, string message) =>
        Assert.Equal(message, Fails(code));

    [Theory]
    [InlineData("(defn a-dog [(d :type Dog)] d) (a-dog (new Animal))")]
    [InlineData("(defn groom [(a :type (Animal :derived))] a) (groom (new Animal))")]
    [InlineData("(defn clone [(a :type (Animal :exact))] a) (clone (new Dog))")]
    [InlineData("(defn f [(d :type System.ArgumentException)] d) (f (new System.Exception))")]
    [InlineData("(defn f [(d :type (System.Exception :derived))] d) (f (new System.Exception))")]
    [InlineData("(defn f [(d :type System.ArgumentException)] d) (let [e (new System.Exception)] (f e))")]
    [InlineData("(defn f [(d :type (System.Exception :exact))] d)\n(defn g [(e :type System.ArgumentException)] (f e))")]
    // Through a name that def or let binds to new.
    [InlineData("(defn a-dog [(d :type Dog)] d)\n(def pet (new Animal))\n(a-dog pet)")]
    [InlineData("(defn clone [(a :type (Animal :exact))] a)\n(defn g [] :returns Any (let [pet (new Dog)] (clone pet)))")]
    public void What_cannot_be_of_the_class_is_reported(string source) =>
        Assert.Equal("wrong-type", Assert.Single(Found(Classes + source)).Code);

    [Theory]
    [InlineData("(defn a-dog [(d :type Dog)] d) (a-dog (new Puppy))")]
    [InlineData("(defclass Leaf (:extends Elsewhere))\n(defn a-dog [(d :type Dog)] d)\n(a-dog (new Leaf))")]
    [InlineData("(defn f [(a :type Animal)] a) (f (new Dog))")]
    [InlineData("(defn groom [(a :type (Animal :derived))] a) (groom (new Puppy))")]
    [InlineData("(defn f [(d :type System.ArgumentException)] d)\n(def xs (atom (new System.Exception)))\n(f @xs)")]
    [InlineData("(defn f [(d :type System.ArgumentException)] d)\n(defn g [(c :type Boolean) (x :type System.ArgumentException)] (f (if c (new System.Exception) x)))")]
    [InlineData("(defn f [(d :type (System.Exception :derived))] d)\n(defn g [(o :type System.Exception)] (if (matches? (System.Exception :exact) o) nil (f o)))")]
    [InlineData("(defn f [(d :type (System.Exception :exact))] d)\n(defn g [(o :type System.Exception)] (if (matches? (System.Exception :derived) o) nil (f o)))")]
    public void What_may_be_of_the_class_is_not_said_to_be_wrong(string source) =>
        Assert.DoesNotContain(Found(Classes + source), f => f.Code == "wrong-type");

    // The checker reads the file's own classes as Any, so has nothing to hold these to.
    [Theory]
    [InlineData("(defn clone [(a :type (Animal :exact))] :returns Any a)\n(defn g [(d :type Dog)] :returns Any (clone d))")]
    [InlineData("(defn g [(d :type Dog)] :returns (Animal :derived) d)")]
    [InlineData("(defn a-dog [(d :type Dog)] :returns Any d)\n(defn g [] :returns Any (let [(mutable pet) (new Animal)] (set! pet (new Dog)) (a-dog pet)))")]
    public void What_is_not_told_of_a_class_of_the_files_is_not_reported(string source) => Assert.Empty(Found(Strict + Classes + source));

    [Theory]
    [InlineData("Animal")]
    [InlineData("System.IO.MemoryStream")]
    public void A_match_of_the_exact_class_and_what_derives_from_it_covers_the_class(string name)
    {
        var source = $"""
            (deftype Only ({name} :exact))
            (deftype Under ({name} :derived))
            (defn f [(a :type (or {name} String))] :returns Any
              (match a (Only m) "a" (Under m) "b" (String s) "c"))
            """;
        Assert.DoesNotContain(Found(Strict + Classes + source), f => f.Code is "incomplete-match" or "strict");
    }

    [Theory]
    [InlineData("(Only m) 1 (String s) 2")]
    [InlineData("(Under m) 1 (String s) 2")]
    public void A_match_of_only_one_of_the_two_leaves_the_class_out(string clauses) => Assert.Contains(
        Found(Strict + "(deftype Only (System.IO.MemoryStream :exact))\n(deftype Under (System.IO.MemoryStream :derived))\n"
              + $"(defn f [(a :type (or System.IO.MemoryStream String))] :returns Any (match a {clauses}))"),
        f => f.Message.Contains("System.IO.MemoryStream"));
}
