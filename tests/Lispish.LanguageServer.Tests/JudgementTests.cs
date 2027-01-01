namespace Lispish.LanguageServer.Tests;

public class JudgementTests
{
    private const string Takes = "(defn take-text [(s :type String)] s)\n(defn pass [(x :type (or String nil))] (take-text x))";

    private static IReadOnlyList<Judgement> Judged(string text, bool strict) =>
        new Checker(() => new Evaluator(), strict: strict).Judgements(text);

    // Both modes record a value that may be nil, whether or not it is reported.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_may_not_fit_is_recorded_with_its_site_and_reason(bool strict)
    {
        var judgement = Assert.Single(Judged(Takes, strict));

        Assert.Equal("x", judgement.Site.ToSyntax());
        Assert.Equal("(or String nil)", judgement.Given.ToString());
        Assert.Equal("String", judgement.Wanted.ToString());
        Assert.Equal((Answer.Maybe, ReasonKind.MayBeNil), (judgement.Verdict.Answer, judgement.Verdict.Why!.Kind));
    }

    [Fact]
    public void What_fits_is_not_recorded() =>
        Assert.Empty(Judged("(defn take-text [(s :type String)] s)\n(take-text \"a\")\n(defn pass [(x :type String)] (take-text x))",
            strict: false));

    [Fact]
    public void A_refusal_is_asked_in_every_mode_and_the_rest_only_in_strict()
    {
        Assert.Equal([Question.NilFromLookup], Enum.GetValues<Question>().Where(q => !Policy.Strict.Asks(q)));
        Assert.Equal([Question.NeverFits], Enum.GetValues<Question>().Where(Policy.Loose.Asks));
    }
}
