using Lispish;

namespace Lispish.Tests;

/// <summary>The collection functions behave as a Clojure programmer expects them to.</summary>
public class ClojureCollectionTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private static EvalException Fails(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(source).ToSyntax());
    }

    [Theory]
    [InlineData("(pr-str 1 :a \"b\")", "\"1 :a \\\"b\\\"\"")]
    [InlineData("(pr-str)", "\"\"")]
    [InlineData("(pr-str [1 2])", "\"[1 2]\"")]
    [InlineData("(apply pr-str '(1 2))", "\"1 2\"")]
    public void Pr_str_takes_any_number_of_values(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(conj [1 2] 3 4)", "[1 2 3 4]")]
    [InlineData("(conj '(1 2) 3 4)", "(4 3 1 2)")]
    [InlineData("(conj nil 1 2)", "(2 1)")]
    [InlineData("(conj (map inc [1 2]) 0)", "(0 2 3)")]
    [InlineData("(conj [1])", "[1]")]
    [InlineData("(conj #{1} 2)", "(set 1 2)")]
    [InlineData("(get (conj {} [:a 1]) :a)", "1")]
    [InlineData("(count (conj {:a 1} {:b 2 :c 3}))", "3")]
    [InlineData("(disj nil 1)", "nil")]
    [InlineData("(assoc [1 2 3] 1 :b)", "[1 :b 3]")]
    [InlineData("(assoc [1] 1 2)", "[1 2]")]
    [InlineData("(assoc [] 0 :a 1 :b)", "[:a :b]")]
    [InlineData("(get (assoc nil :a 1) :a)", "1")]
    [InlineData("(get [10 20] 1)", "20")]
    [InlineData("(get [10 20] 5)", "nil")]
    [InlineData("(get [10 20] -1 :none)", ":none")]
    [InlineData("(get [10 20] :a :none)", ":none")]
    [InlineData("(get \"tea\" 1)", "\\e")]
    [InlineData("(get #{:a} :a)", ":a")]
    [InlineData("(get #{:a} :b :none)", ":none")]
    [InlineData("(get nil :a)", "nil")]
    [InlineData("(nth [10 20] 1)", "20")]
    [InlineData("(nth 1 [10 20])", "20")]
    [InlineData("(nth '(10 20) 5)", "nil")]
    [InlineData("(nth [10 20] 5 :none)", ":none")]
    [InlineData("(nth 5 [10 20] :none)", ":none")]
    [InlineData("(nth [10 nil] 1 :none)", "nil")]
    [InlineData("(nth nil 0)", "nil")]
    [InlineData("(set [1 2 1])", "(set 1 2)")]
    [InlineData("(set '(1 2))", "(set 1 2)")]
    [InlineData("(set nil)", "(set)")]
    [InlineData("(set)", "(set)")]
    [InlineData("(set 1)", "(set 1)")]
    [InlineData("(set 1 2)", "(set 1 2)")]
    [InlineData("(set \"ab\")", "(set \"ab\")")]
    [InlineData("(count (set (map inc [1 2 3])))", "3")]
    public void Collections_take_what_Clojure_gives_them(string source, string expected) =>
        Assert.Equal(Normal(expected), Normal(Eval(source)));

    // Sets print in no set order, so both sides are put in one.
    private static string Normal(string text)
    {
        if (!text.StartsWith("#{") && !text.StartsWith("(set")) return text;
        var items = text.TrimStart('#', '(').TrimStart('{').Replace("set", "").TrimEnd('}', ')')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return "set:" + string.Join(' ', items.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("(remove even? [1 2 3 4])", "(1 3)")]
    [InlineData("(remove (fn [m] (has? m :done)) [{:done true} {:n 1}])", "({:n 1})")]
    [InlineData("(take 3 (remove even? (range)))", "(1 3 5)")]
    [InlineData("(mapcat (fn [x] [x x]) [1 2])", "(1 1 2 2)")]
    [InlineData("(mapcat list [1 2] [3 4])", "(1 3 2 4)")]
    [InlineData("(take 4 (mapcat (fn [x] [x x]) (range)))", "(0 0 1 1)")]
    [InlineData("(mapcat identity [])", "()")]
    [InlineData("(vec '(1 2))", "[1 2]")]
    [InlineData("(vec nil)", "[]")]
    [InlineData("(vec (map inc [1]))", "[2]")]
    [InlineData("(take-while #(< % 3) (range))", "(0 1 2)")]
    [InlineData("(take-while even? [])", "()")]
    [InlineData("(distinct [1 2 1 3 2])", "(1 2 3)")]
    [InlineData("(take 2 (distinct (range)))", "(0 1)")]
    [InlineData("(distinct nil)", "()")]
    [InlineData("(sort-by count [\"ccc\" \"a\" \"bb\"])", "(\"a\" \"bb\" \"ccc\")")]
    [InlineData("(sort-by :n > [{:n 1} {:n 2}])", "({:n 2} {:n 1})")]
    [InlineData("(sort-by identity [])", "()")]
    public void Sequence_functions_of_Clojure_are_built_in(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(conj 5 1)", "conj: expected a collection")]
    [InlineData("(assoc [1] 3 :x)", "outside the vector")]
    [InlineData("(assoc [1] :a :x)", "assoc: expected a whole number")]
    [InlineData("(assoc 5 1 2)", "assoc: expected a map or vector")]
    [InlineData("(disj [1] 1)", "disj: expected a set")]
    [InlineData("(remove 5 [1])", "remove")]
    [InlineData("(mapcat 5 [1])", "mapcat")]
    [InlineData("(vec 5)", "vec")]
    [InlineData("(take-while 5 [1])", "take-while")]
    [InlineData("(distinct 5)", "distinct")]
    [InlineData("(sort-by 5 [1])", "sort-by")]
    [InlineData("(nth 1 2)", "nth")]
    public void Mistakes_are_named_after_the_function_that_was_called(string source, string expected) =>
        Assert.Contains(expected, Fails(source).Message);
}
