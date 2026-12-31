using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>A type definition that running refuses for how it is written is one that check reports, in the same words.</summary>
public sealed class CheckTypeDefinitionTests
{
    public static TheoryData<string> Refused =>
    [
        "(defunion (Expr T) (lit value))",
        "(defunion 5 (a))",
        "(defunion s 5 (a))",
        "(defunion s (5 x))",
        "(defunion s ())",
        "(defunion s (a 5))",
        "(defunion s (a :x))",
        "(defunion s (a x x))",
        "(defunion s (a x-y xY))",
        "(defunion s (a) (a))",
        "(defunion s (s) (b))",
        "(defunion s)",
        "(defunion s \"doc\" (a))",
        "(defunion s (a) :struct)",
        "(defunion s (a) (:members) (:members))",
        "(defunion s :struct (a))",
        "(defunion s (a) long)",
        "(defunion s (:members (static F [] Object 1)) (a))",
        "(defunion s (:meta :doc \"x\") long)",
        "(defunion s long long)",
        "(defunion s long 5)",
        "(defunion s<A> (a x :as (t Integer)))",
        "(defunion s (a) (:meta 5))",
        "(defunion s (a (:meta 5)))",
        "(defunion s (a)) (defunion t (a))",
        "(defunion s (a)) (defunion t (s) (b))",
        "(defunion s (a)) (defunion a (b))",
        "(defunion s (a (:meta :doc \"d\")))",
        "(defunion-types 5 long)",
        "(defunion-types s long long)",
        "(defexception E [5])",
        "(defexception E [a a])",
        "(defprotocol p (f []))",
        "(defprotocol p (p [x]))",
    ];

    public static TheoryData<string> Taken =>
    [
        "(defunion s (a) (b x))",
        "(defunion a (a x))",
        "(defunion s (a)) (defunion s (a) (b))",
        "(defunion s long String)",
        "(defunion s<A> (a (x :type A)) (b :as (s Integer)))",
        "(defunion s (a (x :type s)) (b (:meta (doc \"d\"))) (:meta (doc \"d\")))",
        "(defn f [] (defunion s (a))) (defn g [] (defunion t (a)))",
        "(defunion s (a)) (defunion s (b)) (defunion t (a))",
        "(defunion s (a)) (defunion s long String) (defunion t (a))",
        "(defunion s (a)) (defrecord a [x]) (defunion t (a))",
        "(defexception E [a (b Integer)])",
        "(defprotocol p (f [x]))",
    ];

    [Theory, MemberData(nameof(Refused))]
    public async Task Check_reports_what_running_refuses(string source)
    {
        var ran = await Run(source);
        Assert.NotNull(ran);

        var found = Assert.Single(Check(source), f => f.Code == "bad-form").Whole!;

        Assert.Equal((ran.Title, ran.Primary?.Text), (found.Title, found.Primary?.Text));
    }

    [Theory, MemberData(nameof(Taken))]
    public void Check_takes_what_running_takes(string source) =>
        Assert.DoesNotContain(Check(source), f => f.Code == "bad-form");

    private static IReadOnlyList<Finding> Check(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)];

    private static async Task<Diagnostic?> Run(string source)
    {
        try
        {
            await new Evaluator().EvalAllAsync(source);
            return null;
        }
        catch (EvalException e)
        {
            return e.Diagnostic;
        }
    }
}
