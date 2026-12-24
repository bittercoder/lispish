namespace Lispish.Tests;

// What a program with a mistake in a flow is shown.
[TestClass(DisableParallelization = true)]
public class FlowDiagnosticTests
{
    private static EvalException Fails(string source)
    {
        using var own = new Evaluator();
        return Assert.Throws<EvalException>(() => own.EvalAll(source));
    }

    private static string Rendered(string source) => DiagnosticRenderer.Render(Fails(source));

    [Fact]
    public void An_input_that_names_no_node_is_marked_where_it_is_written()
    {
        const string source = "(flow f\n  (a (flow/source (list 1)))\n  (b (flow/sink (chan 10)) :in zz))";

        Assert.Equal(
            """
            error: Invalid flow
              ┌─ input:3:32
              │
            3 │   (b (flow/sink (chan 10)) :in zz))
              │                                ^^ node b: input "zz" is not a node; did you mean "a"?

            Did you mean:

                (flow f
                  (a (flow/source (list 1)))
                  (b (flow/sink (chan 10)) :in a))
            """.ReplaceLineEndings("\n"),
            Rendered(source));
    }

    [Fact]
    public void Several_problems_are_one_diagnostic_with_a_mark_for_each_and_a_message_on_one_line()
    {
        const string source =
            "(flow f\n  (a (flow/map inc) :in b)\n  (b (flow/map inc) :in a)\n  (c (flow/source (list 1))))";

        var error = Fails(source);
        Assert.DoesNotContain('\n', error.Detail);
        Assert.Equal("flow f: node a: cycle a -> b -> a; feedback loops are not allowed; " +
                     "flow f: node c: output is not read; connect it or end it with a sink", error.Detail);
        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains("2 │   (a (flow/map inc) :in b)\n  │    ^ node a: cycle a -> b -> a", shown);
        Assert.Contains("node c: output is not read", shown);
        Assert.DoesNotContain("in expansion of", shown);
    }

    [Fact]
    public void A_flow_that_is_invalid_is_still_caught_by_its_type()
    {
        using var own = new Evaluator();
        var caught = own.EvalAll(
            "(try (flow f (a (flow/map inc) :in zz)) (catch FlowInvalid e (map (lambda (p) (get p :code)) (.Problems e))))");
        // The data has every problem, though the one that follows from the first is not shown.
        Assert.Equal("(:unbound-input :unread-output)", caught.ToSyntax());
    }
}
