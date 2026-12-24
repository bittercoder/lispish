using Lispish;

namespace Lispish.Tests;

/// <summary>The stage table, the descriptors made from it, and what validate and check say about a graph.</summary>
public class FlowValidationTests
{
    private const string Prelude = @"
(define (mk name specs & more)
  (reduce (lambda (g s)
            (flow/append-node g (nth 0 s) (flow/node (nth 1 s) (nth 2 s) {:id (nth 0 s) :loc (str (nth 0 s) "".lsp:1"")})))
          (apply flow/graph (cons name more))
          specs))
(define (codes g) (map (lambda (p) (get p :code)) (flow/validate g)))
(define (messages g) (join ""\n"" (map (lambda (p) (get p :message)) (flow/validate g))))
(define triage
  (mk 'triage
      (list (list 'tickets (flow/source (list 1 2)) '())
            (list 'route (flow/split inc :ports #(:urgent :normal :spam)) '(tickets))
            (list 'enrich (flow/map inc :parallel 4) '(#(route :normal)))
            (list 'all (flow/merge) '(#(route :urgent) (enrich :buffer 10 :slide)))
            (list 'store (flow/sink inc) '(all))
            (list 'drop-spam (flow/each inc) '(#(route :spam))))))
";

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(Prelude + source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static string Fail(string source) => Assert.ThrowsAny<Exception>(() => Eval(source)).Message;

    // ---- the stage table and descriptors

    [Fact]
    public void TheTableHasEveryOperation() =>
        Assert.Equal("(:batch :distinct :each :filter :map :mapcat :merge :mult :pub :sink :source :split :subflow)",
            Eval("(sort (lambda (a b) (< (System.String:CompareOrdinal (str a) (str b)) 0)) (keys (flow/stages)))"));

    [Fact]
    public void AnEntryIsAMapOfWhatDefstageWrote() =>
        Assert.Equal("(:stage (f) :one)", Eval("(let (e (flow/stage :map)) (list (get e :kind) (get e :args) (get e :output)))"));

    [Fact]
    public void AStageDescriptorHoldsTheFunctionAndTheOptions() =>
        Assert.Equal("true", Eval("(= (flow/map inc :parallel 4) {:kind :stage :op :map :fn inc :opts {:parallel 4}})"));

    [Fact]
    public void ThePositionalArgumentOfBatchIsAnOption() =>
        Assert.Equal("true", Eval("(= (flow/batch 100 :timeout 50) {:kind :stage :op :batch :opts {:size 100 :timeout 50}})"));

    [Fact]
    public void DistinctTakesNoArgument() =>
        Assert.Equal("true", Eval("(= (flow/distinct :by inc) {:kind :stage :op :distinct :opts {:by inc}})"));

    [Fact]
    public void OtherKindsHaveNoOp() =>
        Assert.Equal("true", Eval("(= (flow/split inc :ports #(:a)) {:kind :split :fn inc :ports #(:a) :opts {}})"));

    [Fact]
    public void ASubflowHoldsItsGraph() =>
        Assert.Equal("(:subflow g)", Eval("(let (d (flow/subflow (flow/graph 'g))) (list (get d :kind) (get (get d :graph) :name)))"));

    [Fact]
    public void AMissingArgumentIsAnError() =>
        Assert.Contains("argument", Fail("(flow/map)"));

    [Fact]
    public void AnOptionWithNoValueIsAnError() =>
        Assert.Contains("value", Fail("(flow/map inc :parallel)"));

    [Fact]
    public void ARunFunctionCanBeAttachedToAnOperation() =>
        Assert.Equal("7", Eval("(do (flow/stage-run! :each (lambda () 7)) ((get (flow/stage :each) :run)))"));

    // ---- valid graphs

    [Fact]
    public void TheTriageFlowIsValid() => Assert.Equal("#()", Eval("(flow/validate triage)"));

    [Fact]
    public void CheckGivesBackAValidGraph() => Assert.Equal("triage", Eval("(get (flow/check triage) :name)"));

    // ---- problems

    [Fact]
    public void AnUnboundInputNamesTheInputAndSuggestsTheNearestId()
    {
        var g = "(mk 'g (list (list 'batch (flow/source (list 1)) '()) (list 'ok (flow/sink inc) '(batch)) (list 'out (flow/sink inc) '(batchh))))";
        Assert.Equal("(:unbound-input)", Eval($"(codes {g})"));
        var m = Eval($"(messages {g})");
        Assert.Contains("flow g: node out: ", m);
        Assert.Contains("input \\\"batchh\\\" is not a node", m);
        Assert.Contains("did you mean \\\"batch\\\"?", m);
    }

    [Fact]
    public void NoSuggestionIsMadeForADistantId() =>
        Assert.DoesNotContain("did you mean", Eval("(messages (mk 'g (list (list 'out (flow/sink inc) '(zzzzzzzz)))))"));

    [Fact]
    public void ASplitPortThatIsNotOfferedSaysWhichAre()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'route (flow/split inc :ports #(:urgent :normal :spam)) '(src)) (list 'out (flow/sink inc) '(#(route :urgnt)))))";
        Assert.Contains(":port-not-offered", Eval($"(codes {g})"));
        Assert.Contains("split route offers :urgent :normal :spam", Eval($"(messages {g})"));
    }

    [Fact]
    public void ReadingASplitWithNoPortIsRefused()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'route (flow/split inc :ports #(:a :b)) '(src)) (list 'out (flow/sink inc) '(route))))";
        Assert.Contains(":port-not-offered", Eval($"(codes {g})"));
    }

    [Fact]
    public void ReadingAPortOfAStageIsRefused()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'out (flow/sink inc) '(#(src :x)))))";
        Assert.Equal("(:port-not-offered)", Eval($"(codes {g})"));
        Assert.Contains("source src offers no ports", Eval($"(messages {g})"));
    }

    [Fact]
    public void ReadingASinkIsRefused()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'a (flow/sink inc) '(src)) (list 'b (flow/sink inc) '(a))))";
        Assert.Equal("(:port-not-offered)", Eval($"(codes {g})"));
    }

    [Fact]
    public void AStageTakesExactlyOneInput()
    {
        var g = "(mk 'g (list (list 'a (flow/source (list 1)) '()) (list 'b (flow/source (list 1)) '()) (list 'm (flow/map inc) '(a b)) (list 'out (flow/sink inc) '(m))))";
        Assert.Equal("(:input-arity)", Eval($"(codes {g})"));
        Assert.Contains("a stage takes exactly 1 input, got 2", Eval($"(messages {g})"));
    }

    [Fact]
    public void ASourceTakesNone() =>
        Assert.Contains("a source takes no input, got 1", Eval("(messages (mk 'g (list (list 'a (flow/source (list 1)) '()) (list 'b (flow/source (list 1)) '(a)) (list 'out (flow/sink inc) '(b)))))"));

    [Fact]
    public void AMergeNeedsAtLeastOneInput() =>
        Assert.Contains("a merge takes 1 or more inputs, got 0", Eval("(messages (mk 'g (list (list 'm (flow/merge) '()) (list 'out (flow/sink inc) '(m)))))"));

    [Fact]
    public void ACycleIsShownAsIds()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'a (flow/merge) '(src c)) (list 'b (flow/map inc) '(a)) (list 'c (flow/map inc) '(b))))";
        Assert.Contains(":cycle", Eval($"(codes {g})"));
        Assert.Contains("a -> b -> c -> a", Eval($"(messages {g})"));
    }

    [Fact]
    public void ANodeThatReadsItselfIsACycle() =>
        Assert.Contains("a -> a", Eval("(messages (mk 'g (list (list 'a (flow/map inc) '(a)))))"));

    [Fact]
    public void AnUnreadStageOutputIsReported()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'm (flow/map inc) '(src))))";
        Assert.Equal("(:unread-output)", Eval($"(codes {g})"));
        var m = Eval($"(messages {g})");
        Assert.Contains("output is not read", m);
        Assert.Contains("connect it or end it with a sink", m);
    }

    [Fact]
    public void AnUnreadSplitPortIsNamed()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'route (flow/split inc :ports #(:a :b)) '(src)) (list 'out (flow/sink inc) '(#(route :a)))))";
        Assert.Equal("(:unread-output)", Eval($"(codes {g})"));
        Assert.Contains("output :b is not read", Eval($"(messages {g})"));
    }

    [Fact]
    public void AMultWithNoTapsIsReportedOnce()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'm (flow/mult) '(src))))";
        Assert.Equal("(:mult-no-taps)", Eval($"(codes {g})"));
        Assert.Contains("mult has no taps; its items would be lost", Eval($"(messages {g})"));
    }

    [Fact]
    public void AMultMayHaveManyTaps()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'm (flow/mult) '(src)) (list 'a (flow/sink inc) '(m)) (list 'b (flow/sink inc) '(m))))";
        Assert.Equal("#()", Eval($"(flow/validate {g})"));
    }

    [Theory]
    [InlineData("(flow/map inc :parallel 0)", ":parallel")]
    [InlineData("(flow/map inc :parallel \"x\")", ":parallel")]
    [InlineData("(flow/batch 10 :parallel 2)", ":parallel")]
    [InlineData("(flow/distinct :parallel 2)", ":parallel")]
    [InlineData("(flow/map inc :wobble 1)", ":wobble")]
    [InlineData("(flow/map inc :overflow :spill)", ":overflow")]
    [InlineData("(flow/map inc :buffer -1)", ":buffer")]
    [InlineData("(flow/map inc :on-error :explode)", ":on-error")]
    [InlineData("(flow/map inc :retry -2)", ":retry")]
    [InlineData("(flow/map inc :ordered 1)", ":ordered")]
    [InlineData("(flow/map inc :drop-if 3)", ":drop-if")]
    [InlineData("(flow/batch 0)", ":size")]
    [InlineData("(flow/split inc)", ":ports")]
    [InlineData("(flow/split inc :ports #())", ":ports")]
    [InlineData("(flow/split inc :ports #(\"a\"))", ":ports")]
    public void ABadOptionNamesTheOptionAndTheNode(string descriptor, string option)
    {
        var g = $"(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'm {descriptor} '(src)) (list 'out (flow/sink inc) '(#(m :a)))))";
        var m = Eval($"(messages {g})");
        Assert.Contains(":bad-option", Eval($"(codes {g})"));
        Assert.Contains(option, m);
        Assert.Contains("node m:", m);
    }

    [Fact]
    public void AValidBackoffIsAcceptedInEitherForm() =>
        Assert.Equal("#()", Eval("(flow/validate (mk 'g (list (list 's (flow/source (list 1)) '()) (list 'm (flow/map inc :retry 2 :backoff {:initial 100 :factor 2 :max 5000}) '(s)) (list 'o (flow/sink inc :retry 1 :backoff 50) '(m)))))"));

    [Fact]
    public void ABatchWithASizeAndATimeoutIsValid() =>
        Assert.Equal("#()", Eval("(flow/validate (mk 'g (list (list 's (flow/source (list 1)) '()) (list 'b (flow/batch 10 :timeout 50) '(s)) (list 'o (flow/sink inc) '(b)))))"));

    [Fact]
    public void ABatchSizeThatIsNotAWholeNumberSaysSoRatherThanThatTheOptionIsNotValid()
    {
        var m = Eval("(messages (mk 'g (list (list 's (flow/source (list 1)) '()) (list 'b (flow/batch 0) '(s)) (list 'o (flow/sink inc) '(b)))))");
        Assert.Contains("must be", m);
        Assert.DoesNotContain("not valid", m);
    }

    [Fact]
    public void ASplitOfOnePortIsReadByNamingIt()
    {
        var g = "(mk 'g (list (list 's (flow/source (list 1)) '()) (list 'p (flow/split inc :ports #(:a)) '(s)) (list 'o (flow/sink inc) '(p))))";
        Assert.Equal("(:unread-output :port-not-offered)", Eval($"(codes {g})"));
    }

    [Fact]
    public void ReadingTheSameOutputTwiceIsABadOption()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'a (flow/merge) '(src src)) (list 'out (flow/sink inc) '(a))))";
        Assert.Contains(":bad-option", Eval($"(codes {g})"));
    }

    [Fact]
    public void AMissingFunctionIsReported() =>
        Assert.Equal("(:missing-fn)", Eval("(codes (mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'm (flow/map nil) '(src)) (list 'out (flow/sink inc) '(m)))))"));

    [Fact]
    public void AnUnknownKindIsReportedWithTheKnownOnes()
    {
        var g = "(mk 'g (list (list 'x (assoc (flow/map inc) :kind :bogus) '())))";
        Assert.Equal("(:unknown-kind)", Eval($"(codes {g})"));
        var m = Eval($"(messages {g})");
        Assert.Contains(":bogus", m);
        Assert.Contains(":source", m);
    }

    [Fact]
    public void AnUnknownOpIsReported() =>
        Assert.Equal("(:unknown-kind)", Eval("(codes (mk 'g (list (list 'x (assoc (flow/map inc) :op :nope) '()))))"));

    [Fact]
    public void DeadLetterNeedsADestinationInTheDefaults()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'm (flow/map inc :on-error :dead-letter) '(src)) (list 'out (flow/sink inc) '(m))))";
        Assert.Equal("(:dead-letter-no-destination)", Eval($"(codes {g})"));
        Assert.Contains(":dead-letter", Eval($"(messages {g})"));
        Assert.Equal("#()", Eval("(flow/validate (mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'm (flow/map inc :on-error :dead-letter) '(src)) (list 'out (flow/sink inc) '(m))) :defaults {:dead-letter 'out}))"));
    }

    [Fact]
    public void ADeadLetterIdMustBeASinkOfTheGraph() =>
        Assert.Equal("(:bad-option)", Eval("(codes (mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'out (flow/sink inc) '(src))) :defaults {:dead-letter 'nope}))"));

    [Fact]
    public void BadDefaultsAreReportedWithNoNode()
    {
        Assert.Equal("(:bad-option)", Eval("(codes (mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'out (flow/sink inc) '(src))) :defaults {:buffer -1}))"));
        Assert.Equal("(nil)", Eval("(map (lambda (p) (get p :node)) (flow/validate (mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'out (flow/sink inc) '(src))) :defaults {:buffer -1})))"));
    }

    // ---- subflows

    private const string Enrichment = @"
(define enrichment
  (mk 'enrichment
      (list (list 'lookup (flow/map inc) '())
            (list 'norm (flow/map inc) '(lookup)))
      :inputs {:in 'lookup} :outputs {:out 'norm}))
(define (outer sub-refs sink-refs)
  (mk 'outer
      (list (list 'src (flow/source (list 1)) '())
            (list 'sub (flow/subflow enrichment) sub-refs)
            (list 'out (flow/sink inc) sink-refs))))
";

    [Fact]
    public void AnOpenGraphIsValidAlone() => Assert.Equal("#()", Eval(Enrichment + "(flow/validate enrichment)"));

    [Fact]
    public void ASubflowWithOneInputAndOutputNeedsNoPorts() =>
        Assert.Equal("#()", Eval(Enrichment + "(flow/validate (outer '(src) '(sub)))"));

    [Fact]
    public void ASubflowOutputMayBeNamed() =>
        Assert.Equal("#()", Eval(Enrichment + "(flow/validate (outer '((src :into :in)) '(#(sub :out))))"));

    [Fact]
    public void ASubflowOutputThatIsNotDeclaredIsNotOffered() =>
        Assert.Contains("subflow sub offers :out", Eval(Enrichment + "(messages (outer '(src) '(#(sub :nope))))"));

    [Fact]
    public void ASubflowInputPortThatIsNotDeclaredIsReported() =>
        Assert.Equal("(:bad-subflow)", Eval(Enrichment + "(codes (outer '((src :into :wrong)) '(sub)))"));

    [Fact]
    public void ASubflowWithNoInputEdgeIsAnArityProblem() =>
        Assert.Contains("a subflow takes exactly 1 input, got 0", Eval(Enrichment + "(messages (outer '() '(sub)))"));

    [Fact]
    public void AnInnerTargetThatIsNotANodeIsABadSubflow() =>
        Assert.Equal("(:bad-subflow)", Eval("(codes (mk 'g (list (list 'a (flow/map inc) '())) :inputs {:in 'a} :outputs {:out 'a :bad 'zzz}))"));

    [Fact]
    public void AProblemInsideASubflowIsShownWithTheOuterPrefix()
    {
        var m = Eval(@"
(define bad (mk 'bad (list (list 'lookup (flow/map inc :parallel 0) '())) :inputs {:in 'lookup} :outputs {:out 'lookup}))
(messages (mk 'outer (list (list 'src (flow/source (list 1)) '()) (list 'sub (flow/subflow bad) '(src)) (list 'out (flow/sink inc) '(sub)))))").Trim('"');
        Assert.Contains("node sub/lookup:", m);
        Assert.Contains(":parallel", m);
    }

    // ---- warnings, check and order

    [Fact]
    public void AMergeOfOneInputIsAWarning()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'm (flow/merge) '(src)) (list 'out (flow/sink inc) '(m))))";
        Assert.Equal("(:warning)", Eval($"(map (lambda (p) (get p :level)) (flow/validate {g}))"));
    }

    [Fact]
    public void CheckDoesNotThrowForWarnings() =>
        Assert.Equal("g", Eval("(get (flow/check (mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'm (flow/merge) '(src)) (list 'out (flow/sink inc) '(m))))) :name)"));

    [Fact]
    public void ADeclaredPubTopicThatIsNeverReadIsAWarning() =>
        Assert.Equal("(:topic-not-read)", Eval("(codes (mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'p (flow/pub inc :ports #(:a :b)) '(src)) (list 'out (flow/sink inc) '(#(p :a))))))"));

    [Fact]
    public void CheckThrowsFlowInvalidListingEveryProblemOnALine()
    {
        var g = "(mk 'g (list (list 'src (flow/source (list 1)) '()) (list 'm (flow/map inc :parallel 0) '(nope)) (list 'n (flow/map inc) '(src))))";
        var message = Fail($"(flow/check {g})");
        Assert.Contains("unbound", message.Replace("not a node", "unbound"));
        Assert.DoesNotContain('\n', message);
        var lines = message.Split("; ");
        Assert.True(lines.Length == 2, message);
        Assert.All(lines, line => Assert.StartsWith("flow g: ", line));
        // An output left unread by a misspelt input is not said, though it is among the Problems.
        Assert.Equal("(:unbound-input :unread-output :bad-option :unread-output)",
            Eval($"(try (flow/check {g}) (catch FlowInvalid e (map (lambda (p) (get p :code)) (.Problems e))))"));
    }

    [Fact]
    public void ProblemsFollowNodeOrderThenCodeOrder()
    {
        var g = "(mk 'g (list (list 'a (flow/map inc :parallel 0) '(nope)) (list 'b (flow/map inc) '()) (list 'out (flow/sink inc) '(a))))";
        Assert.Equal("(:unbound-input :bad-option :input-arity :unread-output)", Eval($"(codes {g})"));
    }

    [Fact]
    public void AProblemCarriesItsLocationAndNode() =>
        Assert.Equal("(a \"a.lsp:1\")", Eval("(let (p (first (flow/validate (mk 'g (list (list 'a (flow/map inc) '(nope))))))) (list (get p :node) (get p :loc)))"));

    [Fact]
    public void AnOrderThatDoesNotMatchTheNodesIsReported() =>
        Assert.Contains(":bad-order", Eval("(codes (assoc (mk 'g (list (list 'a (flow/source (list 1)) '()) (list 'o (flow/sink inc) '(a)))) :order #('a)))"));
}
