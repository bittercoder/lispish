using Lispish;

namespace Lispish.Tests;

/// <summary>A misspelt option, column, kind or type is offered as written right.</summary>
[TestClass(DisableParallelization = true)]
public sealed class UnknownNameFixTests
{
    private const string Frames = "(require lispish.frames :as f)\n(define s (f/columns :a (list 1 2) :b (list 3 4)))\n";
    private const string Flow = "(flow g (a (flow/source (list 1))) (b (flow/map println) :in a) (c (flow/sink (chan 1)) :in b))\n";

    private static async Task<string> Fixed(string source)
    {
        using var evaluator = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(async () =>
        {
            foreach (var expression in SourceStore.Parse(source)) await evaluator.EvalAsync(expression);
        });
        return Fix.Apply(source, Assert.Single(error.Diagnostic.Fixes).Edits);
    }

    [Theory]
    [InlineData("(ch/map inc :paralel 2 (to-chan (list 1)))", "(ch/map inc :parallel 2 (to-chan (list 1)))")]
    [InlineData("(define t (ch/mult (to-chan (list 1))))\n(ch/tap t :bufer 1)", "(define t (ch/mult (to-chan (list 1))))\n(ch/tap t :buffer 1)")]
    [InlineData("(ch/pub (lambda (x) x) :port #(:a) (to-chan (list 1)))", "(ch/pub (lambda (x) x) :ports #(:a) (to-chan (list 1)))")]
    [InlineData("(onto-chan! (chan) (list 1) :keep-opn)", "(onto-chan! (chan) (list 1) :keep-open)")]
    [InlineData("(await (supervisor :one-for-one (list) :max-restart 1))", "(await (supervisor :one-for-one (list) :max-restarts 1))")]
    [InlineData("(defstage st :knd :stage)", "(defstage st :kind :stage)")]
    public async Task An_option_of_a_library_function_is_put_right(string source, string corrected) =>
        Assert.Equal(corrected, await Fixed(source));

    [Theory]
    [InlineData("(flow/start g :nme \"x\")", "(flow/start g :name \"x\")")]
    [InlineData("(flow/add-node g (quote d) (flow/sink (chan 1)) :labl \"x\" :in (quote b))", "(flow/add-node g (quote d) (flow/sink (chan 1)) :label \"x\" :in (quote b))")]
    [InlineData("(flow/remove-node g (quote b) :splic true)", "(flow/remove-node g (quote b) :splice true)")]
    [InlineData("(flow/subscribe (flow/start g) println :evry 1)", "(flow/subscribe (flow/start g) println :every 1)")]
    public async Task An_option_of_a_flow_function_is_put_right(string source, string corrected) =>
        Assert.Equal(Flow + corrected, await Fixed(Flow + source));

    [Theory]
    [InlineData("(f/select s :A)", "(f/select s :a)")]
    [InlineData("(f/column s :B)", "(f/column s :b)")]
    [InlineData("(f/where s (> :A 1))", "(f/where s (> :a 1))")]
    [InlineData("(f/join s s :on :a :hwo :left)", "(f/join s s :on :a :how :left)")]
    [InlineData("(f/join s s :on :a :how :lef)", "(f/join s s :on :a :how :left)")]
    [InlineData("(f/pivot-longer s (list :a) :names-too :x)", "(f/pivot-longer s (list :a) :names-to :x)")]
    public async Task A_name_given_to_a_frame_function_is_put_right(string source, string corrected) =>
        Assert.Equal(Frames + corrected, await Fixed(Frames + source));

    [Fact]
    public async Task A_type_typep_does_not_know_is_put_right()
    {
        const string use = "(require lispish.common-lisp :refer (typep))\n";
        Assert.Equal(use + "(typep 1 'integer)", await Fixed(use + "(typep 1 'integr)"));
    }

    [Fact]
    public async Task A_sequence_type_without_its_quote_is_quoted()
    {
        const string use = "(require lispish.common-lisp :refer (concatenate))\n";
        Assert.Equal(use + "(concatenate 'string \"a\" \"b\")", await Fixed(use + "(concatenate string \"a\" \"b\")"));
    }
}
