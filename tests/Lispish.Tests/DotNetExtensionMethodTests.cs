using Lispish;

namespace Lispish.Tests
{
    /// <summary><c>(.Name target args...)</c> where Name is an extension method.</summary>
    public class DotNetExtensionMethodTests
    {
        private static string Eval(string source)
        {
            using var evaluator = new Evaluator();
            SExprBase result = NilValue.Instance;
            foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
            return result.ToSyntax();
        }

        private static void Fails(string message, string source)
        {
            var error = Assert.Throws<EvalException>(() => Eval(source));
            Assert.Equal(message, error.Detail);
            Assert.True(error.Position.IsKnown);
        }

        private const string Fixtures = "(import Lispish.Tests.Extensions) ";
        private const string Numbers = "(new System.Collections.Generic.List<System.Int64> '(3 1 2))";

        [Theory]
        [InlineData("(cached-seq (-> (list 5 1 4 2) (.Where (fn [x] (> x 1))) (.OrderBy (fn [x] x)) "
            + "(.Select (fn [x] (* x 10)))))", "(20 40 50)")]
        [InlineData("(cached-seq (.Where (take 3 '(1 2 3 4)) (fn [x] (> x 1))))", "(2 3)")] // a lazy sequence
        [InlineData("(cached-seq (.Where (cons 1 (take 2 '(2 3))) (fn [x] (> x 1))))", "(2 3)")]
        [InlineData("(cached-seq (.Where \"abc\" (fn [c] (not (equals c \\b)))))", "(\\a \\c)")]
        [InlineData("(cached-seq (.Take (list 1 2 3) 2))", "(1 2)")]
        [InlineData("(.Count (list 1 2 3))", "3")]
        [InlineData("(.Count (list 1 2 3) (fn [x] (> x 1)))", "2")]
        [InlineData("(.First (list 1 2 3))", "1")]
        [InlineData("(.Aggregate (list 1 2 3) (fn [a b] (+ a b)))", "6")]
        [InlineData("(.Aggregate (list 1 2 3) 10 (fn [a b] (+ a b)))", "16")]
        [InlineData("(.Length (.ToArray (list 1 2)))", "2")]
        [InlineData("(.Count (.ToList (list 1 2)))", "2")] // a property comes first
        [InlineData("(.Item (.ToDictionary (list 1 2) (fn [x] x) (fn [x] (* x 10))) 2)", "20")]
        [InlineData("(.Count (.GroupBy (list 1 2 3) (fn [x] (> x 1))))", "2")]
        [InlineData("(.Count " + Numbers + " (fn [x] (> x 1)))", "2")] // a property that takes no arguments
        [InlineData("(.Contains " + Numbers + " 2)", "true")] // the instance method
        [InlineData("(let [xs " + Numbers + "] (.Reverse xs) (cached-seq xs))", "(2 1 3)")] // in place
        [InlineData("(cached-seq (.Reverse (list 1 2 3)))", "(3 2 1)")]
        [InlineData("(.Contains \"abc\" \\b)", "true")]
        [InlineData("(cached-seq (.Select<System.Int64,System.Int64> (list 1 2) (fn [x] (+ x 1))))", "(2 3)")]
        [InlineData("(def select .Select) (cached-seq (select<System.Int64,System.Int64> (list 1) (fn [x] x)))",
            "(1)")]
        [InlineData("(map (fn [xs] (cached-seq (.Select xs (fn [x] (+ x 1))))) (list (list 1) (list 2)))",
            "((2) (3))")]
        [InlineData("(.Count (cast System.Collections.Generic.IEnumerable<System.Int64> " + Numbers + "))", "3")]
        [InlineData("(.Count nil)", "0")] // nil is the empty list
        [InlineData("(cached-seq (.Select (list) (fn [x] x)))", "()")]
        [InlineData("(.Sum (list 1 2 3))", "6")]
        [InlineData(Fixtures + "(.Shout \"hi\")", "\"HI!\"")]
        [InlineData(Fixtures + "(.IsNothing nil)", "true")] // not a collection, so nil is null
        [InlineData("(defn f [] (import Lispish.Tests.Extensions) (.Shout \"a\")) (f)", "\"A!\"")]
        [InlineData("(defn f [s] (.Shout s)) " + Fixtures + "(f \"a\")", "\"A!\"")]
        [InlineData(Fixtures + "(-> \"a\" .Shout)", "\"A!\"")]
        [InlineData("(try (.First (list)) (catch System.InvalidOperationException e \"empty\"))", "\"empty\"")]
        public void Calls(string source, string expected) => Assert.Equal(expected, Eval(source));

        [Theory]
        [InlineData("System.String has no public instance member named Shout", "(.Shout \"a\")")]
        [InlineData("System.String has no public instance member named Nope", "(.Nope \"a\")")]
        [InlineData("Cannot use .Nope on (1)", "(.Nope (list 1))")]
        [InlineData("Cannot use .Nope on nil", "(.Nope nil)")]
        [InlineData("No .Take method takes ((1) \"a\")", "(.Take (list 1) \"a\")")]
        [InlineData("System.String has no public instance member named Shout",
            "(defn f [] (import Lispish.Tests.Extensions) 1) (f) (.Shout \"a\")")]
        public void Errors(string message, string source) => Fails(message, source);

        [Fact]
        public void QueriesRunAfterTheCallThatMadeThemHasReturned()
        {
            using var evaluator = new Evaluator();
            var query = evaluator.Eval(Parser.ParseAll("(.Select (list 1) (fn [x] (+ x 1)))")[0]);
            var items = (System.Collections.IEnumerable)((DotNetObject)query).Value;
            Assert.Equal(2L, Assert.Single(items.Cast<object>()));
        }
    }
}

namespace Lispish.Tests.Extensions
{
    public static class StringExtensions
    {
        public static string Shout(this string s) => s.ToUpperInvariant() + "!";
        public static bool IsNothing(this string? s) => s is null;
    }
}
