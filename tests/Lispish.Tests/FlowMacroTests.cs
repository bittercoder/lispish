using Lispish;

namespace Lispish.Tests;

/// <summary>The flow and pipeline macros: they build the graph map, check it, and say where a slip is.</summary>
public class FlowMacroTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static string Fail(string source)
    {
        var error = Assert.ThrowsAny<Exception>(() => Eval(source));
        return error.Message;
    }

    private static string Shown(string source)
    {
        using var evaluator = new Evaluator();
        return DiagnosticRenderer.Render(Assert.Throws<EvalException>(() => evaluator.EvalAll(source)));
    }

    private const string Triage = """
        (define (classify x) :normal)
        (define (add-customer x) x)
        (define (log-spam x) x)
        (flow triage
          (defaults :buffer 64 :on-error :skip)
          (tickets (flow/source (list 1 2 3)))
          (route   (flow/split classify :ports #(:urgent :normal :spam)) :in tickets)
          (enrich  (flow/map add-customer :parallel 4) :in #(route :normal))
          (all     (flow/merge) :in #(route :urgent) (enrich :buffer 10 :slide))
          (store   (flow/sink (lambda (x) x)) :in all)
          (drop-spam (flow/each log-spam) :in #(route :spam))
          (on-error enrich :retry 3 :backoff 200 :then :skip))
        """;

    // ---- docstrings

    private const string Documented = """
        (define (twice x) (* 2 x))
        (flow doubling
          "Doubles what it is given."
          (src "Where the numbers come from." (flow/source (list 1 2)))
          (dbl "Doubles each number." (flow/map twice) :in src)
          (out (flow/sink println :doc "Prints each one.") :in dbl))
        """;

    [Fact]
    public void AFlowAndItsNodesTakeADocstring() =>
        Assert.Equal("""("Doubles what it is given." "Where the numbers come from." "Doubles each number." "Prints each one." "out")""",
            Eval(Documented + """
                (list (get doubling :doc) (get (get (get doubling :nodes) 'src) :doc) (get (get (get doubling :nodes) 'dbl) :doc)
                      (get (get (get doubling :nodes) 'out) :doc) (get (get (get doubling :nodes) 'out) :label))
                """));

    [Fact]
    public void ADocstringDoesNotChangeWhatTheNodeReads() =>
        Assert.Equal("(src)", Eval(Documented + "(map (lambda (e) (get e :from)) (get (get (get doubling :nodes) 'dbl) :in))"));

    [Fact]
    public void ADocstringMustBeAString() =>
        Assert.Contains("docstring", Fail("(flow g (a 5 (flow/source (list 1))))"));

    [Fact]
    public void ADocstringAloneIsNotANode() =>
        Assert.Contains("descriptor", Fail("""(flow g (a "only words"))"""));

    // ---- flow: clauses

    private static string InTriage(string expression) => Eval(Triage + "\n" + expression);

    [Fact]
    public void AFlowIsTheGraphMapInClauseOrder() =>
        Assert.Equal("true", InTriage("(and (= (get triage :name) 'triage) (= (get triage :order) '#(tickets route enrich all store drop-spam)))"));

    [Fact]
    public void EachClauseKindMakesItsNode() =>
        Assert.Equal("(:source :split :stage :merge :sink :stage)",
            InTriage("(map (lambda (id) (get (get (get triage :nodes) id) :kind)) (get triage :order))"));

    [Fact]
    public void InputsAreCanonicalEdges()
    {
        Assert.Equal("true",
            InTriage("(= (first (get (get (get triage :nodes) 'enrich) :in)) (flow/ref '#(route :normal)))"));
        Assert.Equal("true",
            InTriage("(= (second (get (get (get triage :nodes) 'all) :in)) (flow/ref '(enrich :buffer 10 :slide)))"));
    }

    [Fact]
    public void DefaultsAreEvaluated()
    {
        Assert.Equal("true", InTriage("(= (get triage :defaults) {:buffer 64 :on-error :skip})"));
        Assert.Equal("true", Eval("(flow g (defaults :buffer (+ 2 2)) (s (flow/source (list 1))) (k (flow/sink println) :in s)) (= (get g :defaults) {:buffer 4})"));
    }

    [Fact]
    public void ADeadLetterThatNamesANodeStaysTheId() =>
        Assert.Equal("dlq", Eval("(flow g (defaults :on-error :dead-letter :dead-letter dlq) (s (flow/source (list 1))) (k (flow/sink println) :in s) (dlq (flow/sink println) :in s)) (get (get g :defaults) :dead-letter)"));

    [Fact]
    public void ADeadLetterThatIsNotANodeIsEvaluated() =>
        Assert.Equal("true", Eval("(define box (chan 1)) (flow g (defaults :dead-letter box) (s (flow/source (list 1))) (k (flow/sink println) :in s)) (chan? (get (get g :defaults) :dead-letter))"));

    [Fact]
    public void OnErrorWritesIntoTheNodesOptions() =>
        Assert.Equal("true", InTriage("(= (get (get (get triage :nodes) 'enrich) :opts) {:parallel 4 :retry 3 :backoff 200 :on-error :skip})"));

    [Fact]
    public void OnErrorMayComeBeforeItsNode() =>
        Assert.Equal("true", Eval("(flow g (on-error k :retry 2) (s (flow/source (list 1))) (k (flow/sink println) :in s)) (= (get (get (get g :nodes) 'k) :opts) {:retry 2})"));

    [Fact]
    public void OptionsInTheDescriptorAreKept() =>
        Assert.Equal("true", Eval("(flow g (s (flow/source (list 1))) (m (flow/map identity :parallel 4) :in s) (k (flow/sink println) :in m)) (= (get (get (get g :nodes) 'm) :opts) {:parallel 4})"));

    [Fact]
    public void ASplitKeepsItsPorts() =>
        Assert.Equal("#(:urgent :normal :spam)", InTriage("(get (get (get triage :nodes) 'route) :ports)"));

    [Fact]
    public void TheFormIsTheQuotedDescriptorForm() =>
        Assert.Equal("(flow/map add-customer :parallel 4)", InTriage("(get (get (get triage :nodes) 'enrich) :form)"));

    [Fact]
    public void ALocIsTheLineOfTheClause() =>
        Assert.Equal("\"<input>:6\"", InTriage("(get (get (get triage :nodes) 'tickets) :loc)"));

    [Fact]
    public void TheLabelIsTheId() =>
        Assert.Equal("\"enrich\"", InTriage("(get (get (get triage :nodes) 'enrich) :label)"));

    [Fact]
    public void TheFunctionsAreEvaluatedAndNothingStarts() =>
        Assert.Equal("0", Eval("""
            (define calls (atom 0))
            (define (next) (swap! calls inc) nil)
            (flow g (s (flow/source next)) (k (flow/sink println) :in s))
            (deref calls)
            """));

    [Fact]
    public void ANamedFlowIsDefinedAndIsAlsoTheValue()
    {
        Assert.Equal("true", Eval("(define r (flow g (s (flow/source (list 1))) (k (flow/sink println) :in s))) (= r g)"));
        Assert.Equal("true", Eval("(= (flow g (s (flow/source (list 1))) (k (flow/sink println) :in s)) g)"));
    }

    [Fact]
    public void EvaluatingTwiceGivesEqualGraphs() =>
        Assert.Equal("true", Eval("""
            (define (f x) x)
            (define (build) (flow g (s (flow/source (list 1))) (m (flow/map f) :in s) (k (flow/sink f) :in m)))
            (= (build) (build))
            """));

    [Fact]
    public void ASubflowEmbedsAGraphWithOpenEnds() =>
        Assert.Equal("true", Eval("""
            (define (find-customer x) x)
            (define (normalise-customer x) x)
            (flow enrichment
              (:inputs  {:in lookup})
              (:outputs {:out normalise})
              (lookup (flow/map find-customer :parallel 8))
              (normalise (flow/map normalise-customer) :in lookup))
            (flow orders
              (src (flow/source (list 1)))
              (enrich (flow/subflow enrichment) :in src)
              (out (flow/sink println) :in enrich))
            (and (= (get enrichment :inputs) {:in 'lookup})
                 (= (get enrichment :outputs) {:out 'normalise})
                 (= (get (get (get orders :nodes) 'enrich) :kind) :subflow)
                 (= (get (get (get orders :nodes) 'enrich) :graph) enrichment))
            """));

    [Fact]
    public void ASubflowWithSeveralPortsIsWiredByPort() =>
        Assert.Equal("true", Eval("""
            (flow two
              (:inputs {:left l :right r})
              (:outputs {:out j})
              (l (flow/map identity))
              (r (flow/map identity))
              (j (flow/merge) :in l r))
            (flow outer
              (a (flow/source (list 1)))
              (b (flow/source (list 2)))
              (t (flow/subflow two) :in (a :into :left) (b :into :right))
              (k (flow/sink println) :in t))
            (= (first (get (get (get outer :nodes) 't) :in)) (flow/ref '(a :into :left)))
            """));

    [Fact]
    public void AnEmptyFlowIsValid() =>
        Assert.Equal("#()", Eval("(flow empty) (get empty :order)"));

    // ---- flow: mistakes

    [Fact]
    public void AnUnknownClauseNamesItself()
    {
        var message = Fail("(flow g\n  (s (flow/source (list 1)))\n  5)");
        Assert.Contains("flow g", message);
        Assert.Contains("(line 3,", message);
        Assert.Contains("clause", message);
    }

    [Fact]
    public void AClauseThatIsNotANodeIsMalformed()
    {
        var message = Fail("(flow g\n  (s))");
        Assert.Contains("flow g", message);
        Assert.Contains("(line 2,", message);
        Assert.Contains("(id descriptor", message);
    }

    [Fact]
    public void ATrailingWordThatIsNotInIsRefused() =>
        Assert.Contains(":in", Fail("(flow g (s (flow/source (list 1))) (k (flow/sink println) s))"));

    [Fact]
    public void InWithNoReferencesIsRefused() =>
        Assert.Contains(":in", Fail("(flow g (s (flow/source (list 1))) (k (flow/sink println) :in))"));

    [Fact]
    public void ADoubledDefaultsIsRefused() =>
        Assert.Contains("defaults", Fail("(flow g (defaults :buffer 1) (defaults :buffer 2))"));

    [Fact]
    public void DefaultsNeedPairs() =>
        Assert.Contains("defaults", Fail("(flow g (defaults :buffer))"));

    [Fact]
    public void OnErrorNamesAnExistingNode() =>
        Assert.Contains("nowhere", Fail("(flow g (s (flow/source (list 1))) (k (flow/sink println) :in s) (on-error nowhere :retry 1))"));

    [Fact]
    public void OnErrorTakesKnownKeys() =>
        Assert.Contains(":wobble", Fail("(flow g (s (flow/source (list 1))) (k (flow/sink println) :in s) (on-error s :wobble 1))"));

    [Fact]
    public void ADuplicateIdSaysWhereBothAre()
    {
        var message = Shown("(flow g\n  (s (flow/source (list 1)))\n  (s (flow/source (list 2))))");
        Assert.Contains("is used by two nodes", message);
        Assert.Contains("input:3:4", message);
        // The first of the two is marked too.
        Assert.Contains("2 │   (s (flow/source (list 1)))\n  │    - it is used here first", message);
    }

    [Fact]
    public void AnUnboundInputIsReportedWithItsLine()
    {
        var message = Fail("(flow g\n  (s (flow/source (list 1)))\n  (k (flow/sink println) :in ss))");
        Assert.Contains("node k", message);
        Assert.Contains("did you mean \"s\"", message);
        Assert.Contains("(line 3,", message);
    }

    [Fact]
    public void EveryProblemIsListedAndMarked()
    {
        const string source = "(flow g\n  (s (flow/source (list 1)))\n  (a (flow/map identity) :in s)\n  (b (flow/map identity) :in s))";

        Assert.Equal(2, Fail(source).Split("; ").Count(l => l.Contains("output is not read")));
        var shown = Shown(source);
        Assert.Contains("3 │   (a (flow/map identity) :in s)\n  │    ^ node a: output is not read", shown);
        Assert.Contains("4 │   (b (flow/map identity) :in s))\n  │    - node b: output is not read", shown);
    }

    [Fact]
    public void AWarningDoesNotStopTheDefinition() =>
        Assert.Equal("#(s m k)", Eval("(flow g (s (flow/source (list 1))) (m (flow/merge) :in s) (k (flow/sink println) :in m)) (get g :order)"));

    [Fact]
    public void ABadOptionIsReportedWithItsLine() =>
        Assert.Contains("(line 3,", Fail("(flow g\n  (s (flow/source (list 1)))\n  (k (flow/sink println :parallel 0) :in s))"));

    [Fact]
    public void ADescriptorThatIsNotADescriptorIsRefused() =>
        Assert.Contains("descriptor", Fail("(flow g (s 42))"));

    // ---- form-loc

    [Fact]
    public void FormLocGivesTheLineOfAForm() =>
        Assert.Equal("\"<input>:3\"", Eval("(defmacro where (form) (form-loc form))\n(where\n  (a b))"));

    [Fact]
    public void FormLocOfAFormNobodyWroteIsNil() =>
        Assert.Equal("nil", Eval("(form-loc (list 1 2))"));

    // ---- pipeline

    private const string Etl = """
        (define orders (chan 1))
        (define (parse-order x) x)
        (define (valid? x) true)
        (define (save-batch x) x)
        (pipeline etl
          orders
          (ch/map parse-order :parallel 4)
          (ch/filter valid?)
          (ch/batch 100)
          (ch/each save-batch))
        """;

    [Fact]
    public void APipelineIsALinearFlow() =>
        Assert.Equal("#(orders parse-order valid? batch save-batch)", Eval(Etl + "\n(get etl :order)"));

    [Fact]
    public void PipelineEdgesChainToThePreviousNode() =>
        Assert.Equal("(orders parse-order valid? batch)",
            Eval(Etl + "\n(map (lambda (id) (get (first (get (get (get etl :nodes) id) :in)) :from)) (rest (get etl :order)))"));

    [Fact]
    public void ThePipelineKindsAreSourceStagesAndSink() =>
        Assert.Equal("(:source :stage :stage :stage :stage)",
            Eval(Etl + "\n(map (lambda (id) (get (get (get etl :nodes) id) :kind)) (get etl :order))"));

    [Fact]
    public void BothSpellingsGiveTheSameGraphAndFormsReadAsFlow()
    {
        Assert.Equal("true", Eval("""
            (define src (list 1 2))
            (define (f x) x)
            (define (g x) x)
            (pipeline a src (ch/map f :parallel 2) (ch/each g))
            (pipeline b src (flow/map f :parallel 2) (flow/each g))
            (and (= (get a :order) (get b :order))
                 (= (map (lambda (id) (get (get (get a :nodes) id) :form)) (get a :order))
                    (map (lambda (id) (get (get (get b :nodes) id) :form)) (get b :order))))
            """));
        Assert.Equal("(flow/map f :parallel 2)", Eval("""
            (define (f x) x)
            (pipeline a (list 1) (ch/map f :parallel 2) (ch/each f))
            (get (get (get a :nodes) 'f) :form)
            """));
    }

    [Fact]
    public void PipelineIdsComeFromTheFunctionNamesAndAreDeduplicated() =>
        Assert.Equal("#(source map map-2 filter f f-2 println)", Eval("""
            (define (f x) x)
            (pipeline p
              (list 1 2)
              (ch/map (lambda (x) x))
              (ch/map (lambda (x) (+ x 1)))
              (ch/filter (lambda (x) true))
              (ch/map f)
              (ch/map f)
              (ch/sink println))
            (get p :order)
            """));

    [Fact]
    public void AnExplicitIdWinsAndIsNotEvaluated() =>
        Assert.Equal("#(source parse map f)", Eval("""
            (define (f x) x)
            (pipeline p (list 1) (ch/map f :id parse) (ch/map (lambda (x) x) :id map) (ch/each f))
            (get p :order)
            """));

    [Fact]
    public void AnExplicitIdIsNotAnOptionOfTheNode() =>
        Assert.Equal("true", Eval("""
            (define (f x) x)
            (pipeline p (list 1) (ch/map f :id parse :parallel 2) (ch/each f))
            (= (get (get (get p :nodes) 'parse) :opts) {:parallel 2})
            """));

    [Fact]
    public void AGeneratedIdSkipsAnExplicitOneLaterInTheChain() =>
        Assert.Equal("#(source map-2 map)", Eval("""
            (pipeline p (list 1) (ch/map (lambda (x) x)) (ch/each (lambda (x) x) :id map))
            (get p :order)
            """));

    [Fact]
    public void QualifiedAndMethodSymbolsGiveTheirLastName()
    {
        Assert.Equal("parse-order", Eval("(%flow-symbol-id 'util/parse-order)"));
        Assert.Equal("Trim", Eval("(%flow-symbol-id '.Trim)"));
        Assert.Equal("f", Eval("(%flow-symbol-id 'f)"));
    }

    [Fact]
    public void ASymbolSourceGivesItsIdAndAnExpressionIsCalledSource()
    {
        Assert.Equal("#(orders println)", Eval("(define orders (list 1)) (pipeline p orders (ch/each println)) (get p :order)"));
        Assert.Equal("#(source println)", Eval("(pipeline p (list 1) (ch/each println)) (get p :order)"));
    }

    [Fact]
    public void ASourceStepKeepsItsOptions() =>
        Assert.Equal("true", Eval("(pipeline p (flow/source (chan 1) :close-source true) (ch/each println)) (= (get (get (get p :nodes) 'source) :opts) {:close-source true})"));

    [Fact]
    public void ThePipelineNodesHaveLocs() =>
        Assert.Equal("\"<input>:3\"", Eval("(pipeline p\n  (list 1)\n  (ch/each println))\n(get (get (get p :nodes) 'println) :loc)"));

    [Fact]
    public void AStageWithNoFunctionIsNamedForItsOp() =>
        Assert.Equal("#(source batch println)", Eval("(pipeline p (list 1) (ch/batch 2) (ch/each println))\n(get p :order)"));

    [Fact]
    public void AnUnknownStepIsRefusedWithTheStages()
    {
        var message = Fail("(pipeline p (list 1) (ch/wobble f))");
        Assert.Contains("wobble", message);
        Assert.Contains("map", message);
    }

    [Fact]
    public void AStepThatIsNotAStageCallIsRefused() =>
        Assert.Contains("step", Fail("(pipeline p (list 1) println)"));

    [Fact]
    public void ABranchingStepIsSentToFlow() =>
        Assert.Contains("use flow", Fail("(pipeline p (list 1) (ch/mult))"));

    [Fact]
    public void AnUnendedPipelineIsInvalid() =>
        Assert.Contains("output is not read", Fail("(pipeline p (list 1) (ch/map identity))"));

    [Fact]
    public void ASourceAloneIsInvalid() =>
        Assert.Contains("output is not read", Fail("(pipeline p (list 1))"));

    [Fact]
    public void APipelineNeedsASource() =>
        Assert.Contains("source", Fail("(pipeline p)"));

    [Fact]
    public void AGeneratedIdAvoidsTheWordsOfTheClauses() =>
        Assert.Equal("#(source on-error-2 println)", Eval("""
            (define (on-error x) x)
            (pipeline p (list 1) (ch/map on-error) (ch/each println))
            (get p :order)
            """));

    [Fact]
    public void AStepWithoutItsFunctionIsRefused()
    {
        var message = Fail("(pipeline p (list 1) (ch/map :parallel 4) (ch/each println))");
        Assert.Contains("map", message);
        Assert.Contains("needs 1 argument", message);
    }

    // ---- a pipeline inside a flow

    [Fact]
    public void APipelineClauseStartsWithItsOwnSource() =>
        Assert.Equal("#(a b source identity println)", Eval("""
            (flow g
              (a (flow/source (list 1)))
              (b (flow/sink println) :in a)
              (pipeline (list 2) (ch/map identity) (ch/each println)))
            (get g :order)
            """));

    [Fact]
    public void APipelineClauseContinuesFromAReference() =>
        Assert.Equal("(route :urgent)", Eval("""
            (define (classify x) :urgent)
            (define (handle x) x)
            (flow g
              (a (flow/source (list 1)))
              (route (flow/split classify :ports #(:urgent :other)) :in a)
              (pipeline :in #(route :urgent) (ch/map handle) (ch/each println))
              (rest (flow/sink println) :in #(route :other)))
            (let (e (first (get (get (get g :nodes) 'handle) :in))) (list (get e :from) (get e :port)))
            """));

    [Fact]
    public void NestedPipelineIdsAvoidTheFlowsExplicitIds() =>
        Assert.Equal("#(source map-2 println map sink)", Eval("""
            (flow g
              (pipeline (list 1) (ch/map (lambda (x) x)) (ch/each println))
              (map (flow/source (list 2)))
              (sink (flow/sink println) :in map))
            (get g :order)
            """));

    // ---- layout

    [Fact]
    public void AFlowIsLaidOutWithItsNameOnTheFirstLine() => Assert.Equal(
        "(flow g\n  (s (flow/source xs))\n  (k (flow/sink println) :in s))\n",
        Formatter.Format("(flow g\n(s (flow/source xs))\n          (k (flow/sink println) :in s))"));

    [Fact]
    public void APipelineIsLaidOutWithItsNameOnTheFirstLine() => Assert.Equal(
        "(pipeline p\n  xs\n  (ch/map f))\n",
        Formatter.Format("(pipeline p\nxs\n          (ch/map f))"));
}
