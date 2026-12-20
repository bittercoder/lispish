using Lispish;

namespace Lispish.Tests;

/// <summary>The immutable map and set: {k v} and #{x}, hash-map and set, and assoc, dissoc, conj and disj.</summary>
public class ImmutableMapAndSetTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("{}", "{}")]
    [InlineData("{:a 1}", "{:a 1}")]
    [InlineData("'{:a 1}", "{:a 1}")]
    [InlineData("{:a (+ 1 2)}", "{:a 3}")] // what is in a literal is evaluated; quote it for the data
    [InlineData("'{:a (+ 1 2)}", "{:a (+ 1 2)}")]
    [InlineData("'#{(+ 1 2)}", "#{(+ 1 2)}")]
    [InlineData("(hash-map :a (+ 1 2))", "{:a 3}")]
    [InlineData("(hash-map)", "{}")]
    [InlineData("#{}", "#{}")]
    [InlineData("#{1}", "#{1}")]
    [InlineData("(set (+ 1 1))", "#{2}")]
    [InlineData("(set)", "#{}")]
    [InlineData("{:a {:b #{1}}}", "{:a {:b #{1}}}")]
    public void AMapAndASetAreWrittenWithBracesAndAHashBrace(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(count {:a 1 :b 2})", "2")]
    [InlineData("(count (set 1 2 1))", "2")]
    [InlineData("(get {:a 1} :a)", "1")]
    [InlineData("(get {:a 1} :b)", "nil")]
    [InlineData("(get {:a 1} :b 0)", "0")]
    [InlineData("(get {\"a\" 1} \"a\")", "1")]
    [InlineData("(get {#(1 2) :v} #(1 2))", ":v")]
    [InlineData("(has? {:a nil} :a)", "true")]
    [InlineData("(has? {:a 1} :b)", "false")]
    [InlineData("(has? #{1 2} 2)", "true")]
    [InlineData("(has? #{1 2} 3)", "false")]
    [InlineData("(keys {:a 1})", "(:a)")]
    [InlineData("(vals {:a 1})", "(1)")]
    [InlineData("(empty? {})", "true")]
    [InlineData("(empty? #{1})", "false")]
    public void AMapAndASetAreLookedIn(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(assoc {:a 1} :b 2)", "{:a 1 :b 2}", "{:b 2 :a 1}")]
    [InlineData("(assoc {:a 1} :a 2)", "{:a 2}", "{:a 2}")]
    [InlineData("(assoc {} :a 1 :b 2)", "{:a 1 :b 2}", "{:b 2 :a 1}")]
    [InlineData("(dissoc {:a 1 :b 2} :a)", "{:b 2}", "{:b 2}")]
    [InlineData("(dissoc {:a 1} :z)", "{:a 1}", "{:a 1}")]
    [InlineData("(conj #{1} 2)", "#{1 2}", "#{2 1}")]
    [InlineData("(conj #{1} 1)", "#{1}", "#{1}")]
    [InlineData("(disj #{1 2} 1)", "#{2}", "#{2}")]
    [InlineData("(conj {:a 1} #(:b 2))", "{:a 1 :b 2}", "{:b 2 :a 1}")]
    public void ChangingGivesAnotherCollection(string source, string expected, string orExpected) =>
        Assert.Contains(Eval(source), new[] { expected, orExpected });

    [Theory]
    [InlineData("(let (m {:a 1}) (assoc m :b 2) m)", "{:a 1}")]
    [InlineData("(let (m {:a 1}) (dissoc m :a) m)", "{:a 1}")]
    [InlineData("(let (s #{1}) (conj s 2) s)", "#{1}")]
    [InlineData("(let (s #{1}) (disj s 1) s)", "#{1}")]
    public void ChangingLeavesTheOriginalAlone(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(= {:a 1 :b 2} {:b 2 :a 1})", "true")]
    [InlineData("(= {:a 1} {:a 2})", "false")]
    [InlineData("(= {:a 1} {:a 1 :b 2})", "false")]
    [InlineData("(= #{1 2} #{2 1})", "true")]
    [InlineData("(= #{1 2} #{1 3})", "false")]
    [InlineData("(= {:a #{1 2}} {:a #{2 1}})", "true")]
    [InlineData("(equals #{1} '(1))", "false")]
    [InlineData("(equals {} #{})", "false")]
    [InlineData("(hash-map? {})", "true")]
    [InlineData("(hash-map? #{})", "false")]
    [InlineData("(set? #{})", "true")]
    [InlineData("(set? '(1))", "false")]
    [InlineData("(list? {})", "false")]
    public void AMapAndASetAreComparedByWhatTheyHold(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(first {:a 1})", "#(:a 1)")]
    [InlineData("(map first {:a 1})", "(:a)")]
    [InlineData("(map inc #{1})", "(2)")]
    [InlineData("(count (map identity {:a 1 :b 2}))", "2")]
    [InlineData("(apply + #{1 2 3})", "6")]
    [InlineData("(reduce + 0 (vals {:a 1 :b 2}))", "3")]
    [InlineData("(count (filter even? #{1 2 3 4}))", "2")]
    public void AMapIsASequenceOfEntriesAndASetOfItsItems(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("{:a}")]
    [InlineData("{:a 1 :b}")]
    [InlineData("{:a 1 :a 2}")]
    [InlineData("#{1 2 1}")]
    [InlineData("{:a 1")]
    [InlineData("#{1")]
    [InlineData("}")]
    public void AMalformedLiteralIsAParseError(string text) => Assert.Throws<ParseException>(() => Parser.Parse(text));

    [Theory]
    [InlineData("(hash-map :a)")]
    [InlineData("(assoc {:a 1} :b)")]
    [InlineData("(assoc '(1) :b 2)")]
    [InlineData("(conj 5 1)")]
    public void AWrongCallIsAnError(string source) => Assert.Throws<EvalException>(() => Eval(source));
}
