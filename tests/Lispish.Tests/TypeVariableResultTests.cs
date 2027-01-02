using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode says of a result declared as a type variable, which the run does not check.</summary>
public sealed class TypeVariableResultTests
{
    [Theory]
    [InlineData("(defn pick<A> [(a :type A) (b :type Any)] :returns A (if true b a))")]
    [InlineData("(defn pick<A> [(a :type A) b] :returns A b)")]
    [InlineData("(defn pick<A> [(a :type A) (b :type Any)] :returns A (let [c b] c))")]
    public void A_value_that_may_be_anything_is_reported_in_strict_mode_only(string code)
    {
        Assert.Contains(Found("strict", code), f => f.Severity == 1 && f.Message.Contains("not A"));
        Assert.DoesNotContain(Found("loose", code), f => f.Severity == 1);
    }

    [Theory]
    [InlineData("(defn same<A> [(a :type A)] :returns A a)")]
    [InlineData("(defn pick<A> [(a :type A) (b :type A)] :returns A (if true b a))")]
    [InlineData("(defn held<A> [(a :type (Atom A))] :returns A (deref a))")]
    [InlineData("(defn got<A> [(m :type (Map Keyword A)) (d :type A)] :returns A (get m :k d))")]
    [InlineData("(defn applied<A> [(f :type (fn [A] A)) (a :type A)] :returns A (f a))")]
    [InlineData("(defn f<A> [(a :type A) b] :returns A (let [b a] b))")]
    public void A_value_of_the_variable_is_not(string code) =>
        Assert.DoesNotContain(Found("strict", code), f => f.Severity == 1);

    private static IReadOnlyList<Finding> Found(string mode, string code) =>
        [.. new Checker(() => new Evaluator()).CheckText($"(language :types :{mode})\n{code}")];
}
