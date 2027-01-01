namespace Lispish.Tests;

public sealed class AssumeTests
{
    // Steps are the evaluations of a call, so an %assume that was run would be one more.
    private static int StepsTaken(Evaluator evaluator, string code)
    {
        for (var limit = 1; ; limit++)
        {
            evaluator.LimitSteps(limit);
            try
            {
                evaluator.EvalAll(code);
                evaluator.LimitSteps(null);
                return limit;
            }
            catch (StepLimitExceeded)
            {
            }
        }
    }

    [Fact]
    public void The_library_takes_no_step_for_what_it_assumes()
    {
        using var evaluator = new Evaluator([.. Core.Definitions, .. Parser.ParseAll("""
            (defn plain [x] (list x [x] {:a x}))
            (defn assuming [x] (%assume Seq (list (%assume Any x) [(%assume Any x)] {:a (%assume Any x)})))
            """)]);

        Assert.Equal(StepsTaken(evaluator, "(plain 1)"), StepsTaken(evaluator, "(assuming 1)"));
        Assert.Equal("(1 [1] {:a 1})", evaluator.EvalAll("(assuming 1)").ToSyntax());
    }

    [Fact]
    public void What_a_template_unquotes_takes_no_step_for_it_either()
    {
        using var evaluator = new Evaluator([.. Core.Definitions, .. Parser.ParseAll("""
            (defmacro plain [x] `(list ~x))
            (defmacro assuming [x] `(list ~(%assume Any x)))
            (defmacro writing [x] `(%assume Any ~x))
            """)]);

        Assert.Equal(StepsTaken(evaluator, "(plain 1)"), StepsTaken(evaluator, "(assuming 1)"));
        Assert.Equal("(%assume Any 1)", evaluator.EvalAll("(macroexpand-1 '(writing 1))").ToSyntax());
    }

    [Fact]
    public void A_program_may_still_assume()
    {
        using var evaluator = new Evaluator();

        Assert.Equal("(%assume Integer 2)",
            evaluator.EvalAll("(str (quote (%assume Integer 2)))").ToSyntax().Trim('"'));
        Assert.Equal("2", evaluator.EvalAll("(%assume Integer 2)").ToSyntax());
    }
}
