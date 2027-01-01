using Lispish;

namespace Lispish.Tests;

/// <summary>The graph transforms: pure functions from a flow graph to a new one, each checked before it is returned.</summary>
public class FlowTransformTests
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

    private const string Linear = """
        (defn twice [x] (* x 2))
        (flow lin
          (src (flow/source (list 1 2 3)))
          (dbl (flow/map twice) :in src)
          (out (flow/sink println) :in dbl))
        """;

    private const string Triage = """
        (defn classify [x] :normal)
        (defn add-customer [x] x)
        (flow triage
          (tickets (flow/source (list 1 2 3)))
          (route   (flow/split classify :ports [:urgent :normal :spam]) :in tickets)
          (enrich  (flow/map add-customer :parallel 4) :in [route :normal])
          (all     (flow/merge) :in [route :urgent] (enrich :buffer 10 :slide))
          (store   (flow/sink (fn [x] x)) :in all)
          (drop-spam (flow/each (fn [x] x)) :in [route :spam]))
        """;

    private const string Nested = """
        (def inner
          (flow inner
            (:inputs {:in lookup})
            (:outputs {:out norm})
            (lookup (flow/map inc))
            (norm (flow/map dec) :in lookup)))
        (def mid
          (flow mid
            (:inputs {:in pre})
            (:outputs {:out post})
            (pre (flow/map inc))
            (e (flow/subflow inner) :in pre)
            (post (flow/map dec) :in e)))
        (flow outer
          (src (flow/source (list 1)))
          (enrich (flow/subflow mid) :in src)
          (out (flow/sink println) :in enrich))
        """;

    private static string OnLinear(string expression) => Eval(Linear + "\n" + expression);
    private static string OnTriage(string expression) => Eval(Triage + "\n" + expression);
    private static string OnNested(string expression) => Eval(Nested + "\n" + expression);

    // ---- add-node

    [Fact]
    public void AddNodeAppendsLastReadingTheGivenInputs() =>
        Assert.Equal("[src dbl out more]",
            OnLinear("(get (flow/add-node lin 'more (flow/sink println) :in 'dbl) :order)"));

    [Fact]
    public void AddNodeMakesCanonicalEdgesAndAGraphThatChecks() =>
        Assert.Equal("true",
            OnLinear("""
                (let [g (flow/add-node lin 'more (flow/sink println) :in 'dbl)]
                  (and (= (first (get (get (get g :nodes) 'more) :in)) (flow/ref 'dbl))
                       (empty? (flow/validate g))))
                """));

    [Fact]
    public void AddNodeTakesALabelAndLocation() =>
        Assert.Equal("(\"Extra\" \"x.lsp:3\")",
            OnLinear("""
                (let [n (get (get (flow/add-node lin 'more (flow/sink println) :in 'dbl :label "Extra" :loc "x.lsp:3") :nodes) 'more)]
                  (list (get n :label) (get n :loc)))
                """));

    [Fact]
    public void AddNodeLeavesTheOriginalAlone() =>
        Assert.Equal("[src dbl out]",
            OnLinear("(do (flow/add-node lin 'more (flow/sink println) :in 'dbl) (get lin :order))"));

    [Fact]
    public void AddNodeRefusesADuplicateId() =>
        Assert.Contains("the id \"dbl\" is used by two nodes", Fail(Linear + "(flow/add-node lin 'dbl (flow/map inc) :in 'src)"));

    [Fact]
    public void AddNodeRefusesAnUnknownInput() =>
        Assert.Contains("input \"dpl\" is not a node; did you mean \"dbl\"?",
            Fail(Linear + "(flow/add-node lin 'more (flow/sink println) :in 'dpl)"));

    [Fact]
    public void AddNodeRefusesANodeThatWouldBeLeftWithoutItsInput() =>
        Assert.Contains("more", Fail(Linear + "(flow/add-node lin 'more (flow/map inc))"));

    // ---- replace-node

    [Fact]
    public void ReplaceNodeWithADescriptorKeepsPositionInputAndConsumers() =>
        Assert.Equal("([src dbl out] true true)",
            OnLinear("""
                (let [g (flow/replace-node lin 'dbl (flow/filter (fn [x] true)))]
                  (list (get g :order)
                        (= (get (get (get g :nodes) 'dbl) :in) (get (get (get lin :nodes) 'dbl) :in))
                        (= (get (get (get g :nodes) 'dbl) :op) :filter)))
                """));

    [Fact]
    public void ReplaceNodeKeepsTheLocationAndTheLabel() =>
        Assert.Equal("(\"Doubler\" \"f.lsp:9\")",
            Eval("""
                (flow g
                  (src (flow/source (list 1)))
                  (dbl (flow/map inc :label "Doubler") :in src)
                  (out (flow/sink println) :in dbl))
                (let [g2 (assoc g :nodes (assoc (get g :nodes) 'dbl (assoc (get (get g :nodes) 'dbl) :loc "f.lsp:9")))
                      n (get (get (flow/replace-node g2 'dbl (flow/map dec)) :nodes) 'dbl)]
                  (list (get n :label) (get n :loc)))
                """));

    [Fact]
    public void ReplaceNodeWithAFunctionChangesOnlyTheFunction() =>
        Assert.Equal("(true true)",
            OnLinear("""
                (let [g (flow/replace-node lin 'dbl inc)
                      old (get (get lin :nodes) 'dbl)
                      new (get (get g :nodes) 'dbl)]
                  (list (= (get new :fn) inc)
                        (= (dissoc new :fn) (dissoc old :fn))))
                """));

    [Fact]
    public void ReplaceNodeOfASourceTakesASequence() =>
        Assert.Equal("(7 8)",
            OnLinear("(get (get (get (flow/replace-node lin 'src (list 7 8)) :nodes) 'src) :fn)"));

    [Fact]
    public void ReplaceNodeLeavesTheOriginalAlone() =>
        Assert.Equal("true",
            OnLinear("(do (flow/replace-node lin 'dbl inc) (= (get (get (get lin :nodes) 'dbl) :fn) twice))"));

    [Fact]
    public void ReplaceNodeRefusesAnUnknownId() =>
        Assert.Contains("there is no node \"dpl\" in this flow; did you mean \"dbl\"?", Fail(Linear + "(flow/replace-node lin 'dpl inc)"));

    [Fact]
    public void ReplaceNodeRefusesAReplacementThatLeavesAConsumerWithNothingToRead() =>
        Assert.Contains("out", Fail(Linear + "(flow/replace-node lin 'dbl (flow/sink println))"));

    // ---- remove-node

    [Fact]
    public void RemoveNodeDropsALeaf() =>
        Assert.Equal("([src dbl out] false)",
            OnLinear("""
                (let [g (flow/remove-node (flow/add-node lin 'extra (flow/sink println) :in 'dbl) 'extra)]
                  (list (get g :order) (has? (get g :nodes) 'extra)))
                """));

    [Fact]
    public void RemoveNodeRefusesWhileConsumersRemain() =>
        Assert.Contains("cannot be removed yet: out still reads from it", Fail(Linear + "(flow/remove-node lin 'dbl)"));

    [Fact]
    public void SpliceRewiresConsumersToTheProducerKeepingTheirEdgeOptions() =>
        Assert.Equal("([tickets route all store drop-spam] (route :buffer 10 :slide))",
            OnTriage("""
                (let [g (flow/remove-node triage 'enrich :splice true)
                      e (second (get (get (get g :nodes) 'all) :in))]
                  (list (get g :order)
                        (list (get e :from) :buffer (get e :buffer) (get e :overflow))))
                """));

    [Fact]
    public void SpliceReadsThroughToThePortOfTheProducer() =>
        Assert.Equal("(route :normal)",
            OnTriage("""
                (let [e (second (get (get (get (flow/remove-node triage 'enrich :splice true) :nodes) 'all) :in))]
                  (list (get e :from) (get e :port)))
                """));

    [Fact]
    public void SpliceOnALinearFlowJoinsTheNeighbours() =>
        Assert.Equal("([src out] src)",
            OnLinear("""
                (let [g (flow/remove-node lin 'dbl :splice true)]
                  (list (get g :order) (get (first (get (get (get g :nodes) 'out) :in)) :from)))
                """));

    [Fact]
    public void SpliceRefusesANodeWithSeveralOutputs() =>
        Assert.Contains("cannot be spliced out", Fail(Triage + "(flow/remove-node triage 'route :splice true)"));

    [Fact]
    public void SpliceRefusesASource() =>
        Assert.Contains("cannot be spliced out", Fail(Linear + "(flow/remove-node lin 'src :splice true)"));

    [Fact]
    public void RemoveNodeRefusesAnUnknownId() =>
        Assert.Contains("there is no node \"nope\"", Fail(Linear + "(flow/remove-node lin 'nope)"));

    [Fact]
    public void RemoveNodeLeavesTheOriginalAlone() =>
        Assert.Equal("[src dbl out]",
            OnLinear("(do (flow/remove-node (flow/add-node lin 'extra (flow/sink println) :in 'dbl) 'extra) (get lin :order))"));

    // ---- connect, disconnect, reconnect

    private const string Fan = """
        (flow fan
          (a (flow/source (list 1)))
          (b (flow/source (list 2)))
          (m (flow/merge) :in a)
          (out (flow/sink println) :in m)
          (side (flow/sink println) :in b))
        """;

    [Fact]
    public void ConnectAppendsAnEdgeToTheInputs() =>
        Assert.Equal("(a b)",
            Eval(Fan + "(map (fn [e] (get e :from)) (get (get (get (flow/connect fan 'b 'm) :nodes) 'm) :in))"));

    [Fact]
    public void ConnectTakesAPortReferenceWithOptions() =>
        Assert.Equal("(route :normal 5)",
            OnTriage("""
                (let [g (flow/connect triage '([route :normal] :buffer 5) 'all)
                      e (nth 2 (get (get (get g :nodes) 'all) :in))]
                  (list (get e :from) (get e :port) (get e :buffer)))
                """));

    [Fact]
    public void ConnectRefusesAnUnknownTarget() =>
        Assert.Contains("there is no node \"zz\"", Fail(Fan + "(flow/connect fan 'b 'zz)"));

    [Fact]
    public void ConnectRefusesAnUnknownSource() =>
        Assert.Contains("input \"zz\" is not a node", Fail(Fan + "(flow/connect fan 'zz 'm)"));

    [Fact]
    public void ConnectRefusesTheSameEdgeTwice() =>
        Assert.Contains("already reads a, and the same edge cannot be added twice", Fail(Fan + "(flow/connect fan 'a 'm)"));

    [Fact]
    public void ConnectRefusesAnEdgeThatMakesACycle() =>
        Assert.Contains("cycle", Fail("""
            (flow ring
              (src (flow/source (list 1)))
              (m (flow/merge) :in src)
              (n (flow/map inc) :in m)
              (out (flow/sink println) :in n))
            (flow/connect ring 'n 'm)
            """));

    [Fact]
    public void ConnectLeavesTheOriginalAlone() =>
        Assert.Equal("1", Eval(Fan + "(do (flow/connect fan 'b 'm) (count (get (get (get fan :nodes) 'm) :in)))"));

    [Fact]
    public void DisconnectRemovesTheEdge() =>
        Assert.Equal("(a)",
            Eval("""
                (flow fan2
                  (a (flow/source (list 1)))
                  (b (flow/source (list 2)))
                  (m (flow/merge) :in a b)
                  (out (flow/sink println) :in m)
                  (side (flow/sink println) :in b))
                (map (fn [e] (get e :from)) (get (get (get (flow/disconnect fan2 'b 'm) :nodes) 'm) :in))
                """));

    [Fact]
    public void DisconnectRefusesAnEdgeThatIsNotThere() =>
        Assert.Contains("does not read b, so there is no edge to remove", Fail(Fan + "(flow/disconnect fan 'b 'm)"));

    [Fact]
    public void DisconnectRefusesToLeaveANodeWithoutItsInput() =>
        Assert.Contains("m", Fail(Fan + "(flow/disconnect fan 'a 'm)"));

    [Fact]
    public void ReconnectMovesAnEdgeInPlace() =>
        Assert.Equal("(c b)",
            Eval("""
                (flow trio
                  (a (flow/source (list 1)))
                  (b (flow/source (list 2)))
                  (c (flow/source (list 3)))
                  (m (flow/merge) :in a b)
                  (out (flow/sink println) :in m)
                  (side-a (flow/sink println) :in a)
                  (side-c (flow/sink println) :in c))
                (map (fn [e] (get e :from)) (get (get (get (flow/reconnect trio 'a 'm 'c) :nodes) 'm) :in))
                """));

    // ---- diff

    [Fact]
    public void DiffOfAGraphWithItselfIsEmpty() =>
        Assert.Equal("true", OnTriage("(empty? (flow/diff triage triage))"));

    [Fact]
    public void DiffNamesAddedNodesAndEdges() =>
        Assert.Equal("([more] [[dbl nil more]])",
            OnLinear("""
                (let [d (flow/diff lin (flow/add-node lin 'more (flow/sink println) :in 'dbl))]
                  (list (get (get d :nodes) :added) (get (get d :edges) :added)))
                """));

    [Fact]
    public void DiffNamesRemovedNodesAndEdges() =>
        Assert.Equal("([extra] [[dbl nil extra]])",
            OnLinear("""
                (let [more (flow/add-node lin 'extra (flow/sink println) :in 'dbl)
                      d (flow/diff more lin)]
                  (list (get (get d :nodes) :removed) (get (get d :edges) :removed)))
                """));

    [Fact]
    public void DiffNamesChangedKeysAsOldNewPairs() =>
        Assert.Equal("([:map :filter] true)",
            OnTriage("""
                (let [g (flow/replace-node triage 'enrich (flow/filter add-customer))
                      d (flow/diff triage g)
                      c (get (get (get d :nodes) :changed) 'enrich)]
                  (list (get c :op) (has? c :opts)))
                """));

    [Fact]
    public void DiffIgnoresTheFunctionAndTheLocation() =>
        Assert.Equal("true", OnLinear("(empty? (flow/diff lin (flow/replace-node lin 'dbl inc)))"));

    [Fact]
    public void DiffSeesAChangedEdgeOption() =>
        Assert.Equal("(all)",
            OnTriage("""
                (let [g (flow/reconnect triage 'enrich 'all '(enrich :buffer 3))]
                  (keys (get (get (flow/diff triage g) :nodes) :changed)))
                """));

    [Fact]
    public void DiffIsSymmetric() =>
        Assert.Equal("(true true true)",
            OnLinear("""
                (let [g (flow/add-node (flow/replace-node lin 'dbl (flow/filter inc)) 'more (flow/sink println) :in 'dbl)
                      ab (flow/diff lin g) ba (flow/diff g lin)]
                  (list (= (get (get ab :nodes) :added) (get (get ba :nodes) :removed))
                        (= (get (get ab :edges) :added) (get (get ba :edges) :removed))
                        (= (get (get (get (get ab :nodes) :changed) 'dbl) :op)
                           (reverse (get (get (get (get ba :nodes) :changed) 'dbl) :op)))))
                """));

    [Fact]
    public void DiffNamesChangedDefaultsAndPolicies() =>
        Assert.Equal("(true true)",
            OnLinear("""
                (let [d (flow/diff lin (flow/add-policy (assoc lin :defaults {:buffer 4}) :all :retry 2))]
                  (list (= (get d :defaults) (list {} {:buffer 4}))
                        (= (count (second (get d :policies))) 1)))
                """));

    [Fact]
    public void DiffSummaryIsReadable() =>
        Assert.Equal("\"added node more\\nadded edge dbl -> more\"",
            OnLinear("(flow/diff-summary (flow/diff lin (flow/add-node lin 'more (flow/sink println) :in 'dbl)))"));

    [Fact]
    public void DiffSummaryOfNoChangesSaysSo() =>
        Assert.Equal("\"no changes\"", OnLinear("(flow/diff-summary (flow/diff lin lin))"));

    [Fact]
    public void DiffSummaryShowsChangedKeys() =>
        Assert.Contains("changed node dbl: :op :map -> :filter",
            OnLinear("(flow/diff-summary (flow/diff lin (flow/replace-node lin 'dbl (flow/filter inc))))"));

    // ---- outline

    [Fact]
    public void OutlineSummarisesEachNodeInOrder() =>
        Assert.Equal("[[src :source []] [dbl :map [src]] [out :sink [dbl]]]",
            OnLinear("(flow/outline lin)"));

    [Fact]
    public void OutlineShowsPortsOnTheEdges() =>
        Assert.Equal("[enrich :map [[route :normal]]]",
            OnTriage("(nth 2 (flow/outline triage))"));

    // ---- inline

    [Fact]
    public void InlineFlattensASubflowIntoPrefixedIds() =>
        Assert.Equal("[[src :source []] [enrich/lookup :map [src]] [enrich/norm :map [enrich/lookup]] [out :sink [enrich/norm]]]",
            OnNested("""
                (flow/outline (flow/inline
                  (flow outer1
                    (src (flow/source (list 1)))
                    (enrich (flow/subflow inner) :in src)
                    (out (flow/sink println) :in enrich))))
                """));

    [Fact]
    public void InlineOneIdLeavesInnerSubflowsAlone() =>
        Assert.Equal("[[src :source []] [enrich/pre :map [src]] [enrich/e :subflow [enrich/pre]] [enrich/post :map [enrich/e]] [out :sink [enrich/post]]]",
            OnNested("(flow/outline (flow/inline outer 'enrich))"));

    [Fact]
    public void InlineWithoutIdFlattensNestedSubflows() =>
        Assert.Equal("[[src :source []] [enrich/pre :map [src]] [enrich/e/lookup :map [enrich/pre]] [enrich/e/norm :map [enrich/e/lookup]] [enrich/post :map [enrich/e/norm]] [out :sink [enrich/post]]]",
            OnNested("(flow/outline (flow/inline outer))"));

    [Fact]
    public void InlinedGraphIsValidAndHasNoSubflows() =>
        Assert.Equal("(true true)",
            OnNested("""
                (let [g (flow/inline outer)]
                  (list (empty? (flow/validate g))
                        (empty? (filter (fn [id] (= (get (get (get g :nodes) id) :kind) :subflow)) (get g :order)))))
                """));

    [Fact]
    public void InlineKeepsTheEdgeOptionsOfTheOuterEdges() =>
        Assert.Equal("(5 :slide)",
            OnNested("""
                (flow tuned
                  (src (flow/source (list 1)))
                  (enrich (flow/subflow inner) :in (src :buffer 5 :slide))
                  (out (flow/sink println) :in enrich))
                (let [e (first (get (get (get (flow/inline tuned) :nodes) 'enrich/lookup) :in))]
                  (list (get e :buffer) (get e :overflow)))
                """));

    [Fact]
    public void InlineRoutesNamedPorts() =>
        Assert.Equal("[[a :source []] [b :source []] [sub/p :map [a]] [sub/q :map [b]] [sub/j :merge [sub/p sub/q]] [out :sink [sub/j]]]",
            Eval("""
                (def two
                  (flow two
                    (:inputs {:x p :y q})
                    (:outputs {:z j})
                    (p (flow/map inc))
                    (q (flow/map inc))
                    (j (flow/merge) :in p q)))
                (flow wide
                  (a (flow/source (list 1)))
                  (b (flow/source (list 2)))
                  (sub (flow/subflow two) :in (a :into :x) (b :into :y))
                  (out (flow/sink println) :in sub))
                (flow/outline (flow/inline wide 'sub))
                """));

    [Fact]
    public void InlineNamesThePortsOfASubflowWhenAnEdgeReadsAPortItHasNot() =>
        Assert.Contains("its outputs ports are :out", Fail(Nested + """

            (let [nodes (get outer :nodes)]
              (flow/inline (assoc outer :nodes (assoc nodes 'out (assoc (get nodes 'out) :in [(flow/ref '[enrich :wrong])])))))
            """));

    [Fact]
    public void DiffSummaryTakesEdgesWrittenAsLists() =>
        Assert.Equal("\"added edge a -> b\"",
            Eval("(flow/diff-summary {:edges {:added (list (list 'a nil 'b))}})"));

    [Fact]
    public void InlineRefusesANodeThatIsNotASubflow() =>
        Assert.Contains("is a stage, not a subflow", Fail(Linear + "(flow/inline lin 'dbl)"));

    [Fact]
    public void InlineLeavesTheOriginalAlone() =>
        Assert.Equal("[src enrich out]",
            OnNested("(do (flow/inline outer) (get outer :order))"));

    [Fact]
    public void InlineBakesTheInnerDefaultsIntoTheInnerNodes() =>
        Assert.Equal("(7 nil)",
            Eval("""
                (def tuned-inner
                  (flow tuned-inner
                    (defaults :buffer 7)
                    (:inputs {:in a})
                    (:outputs {:out a})
                    (a (flow/map inc))))
                (flow host
                  (src (flow/source (list 1)))
                  (s (flow/subflow tuned-inner) :in src)
                  (out (flow/sink println) :in s))
                (let [g (flow/inline host)]
                  (list (get (get (get (get g :nodes) 's/a) :opts) :buffer)
                        (get (get (get (get g :nodes) 'out) :opts) :buffer)))
                """));

    [Fact]
    public void InlineAimsTheInnerPoliciesAtTheInnerNodes() =>
        Assert.Equal("(1 true false)",
            OnNested("""
                (def pinner (flow/add-policy inner :map :retry 2))
                (flow phost
                  (src (flow/source (list 1)))
                  (s (flow/subflow pinner) :in src)
                  (out (flow/sink println) :in s))
                (let [ps (get (flow/inline phost) :policies) m (get (first ps) :match)]
                  (list (count ps) (has? m 's/lookup) (has? m 'out)))
                """));

    [Fact]
    public void InlineRetargetsOuterPoliciesThatNameTheSubflow() =>
        Assert.Equal("(true false)",
            OnNested("""
                (let [g (flow/add-policy (flow/inline outer 'enrich) :all :retry 1)
                      h (flow/add-policy outer (set 'enrich) :retry 3)
                      m (get (first (get (flow/inline h) :policies)) :match)]
                  (list (has? m 'enrich/pre) (has? m 'enrich)))
                """));

    [Fact]
    public void InlineBakesInnerDefaultsOnlyWhereANodeTakesThem() =>
        Assert.Equal("true",
            Eval("""
                (def rich
                  (flow rich
                    (defaults :buffer 7 :parallel 2)
                    (:inputs {:in a})
                    (:outputs {:out a})
                    (a (flow/map inc))
                    (z (flow/sink println) :in a)))
                (flow host2
                  (src (flow/source (list 1)))
                  (s (flow/subflow rich) :in src)
                  (out (flow/sink println) :in s))
                (let [g (flow/inline host2)]
                  (and (= (get (get (get (get g :nodes) 's/a) :opts) :parallel) 2)
                       (= (get (get (get (get g :nodes) 's/z) :opts) :parallel) 2)))
                """));

    // ---- policies

    [Fact]
    public void AddPolicyAppendsARule() =>
        Assert.Equal("(1 :map 3 :skip)",
            OnLinear("""
                (let [ps (get (flow/add-policy lin :map :retry 3 :then :skip) :policies)
                      p (first ps)]
                  (list (count ps) (get p :match) (get p :retry) (get p :then)))
                """));

    [Fact]
    public void AddPolicyRefusesAnUnknownKindOrOption()
    {
        Assert.Contains("is not :all, a kind or a stage op", Fail(Linear + "(flow/add-policy lin :mapp :retry 3)"));
        Assert.Contains("unknown keyword :retries", Fail(Linear + "(flow/add-policy lin :map :retries 3)"));
        Assert.Contains("which is not a node of this flow", Fail(Linear + "(flow/add-policy lin (set 'nope) :retry 3)"));
    }

    [Fact]
    public void AddPolicyRefusesABadSelector() =>
        Assert.Contains("a policy's :match must be", Fail(Linear + "(flow/add-policy lin 5 :retry 3)"));

    [Fact]
    public void AddPolicyLeavesTheOriginalAlone() =>
        Assert.Equal("[]", OnLinear("(do (flow/add-policy lin :all :retry 1) (get lin :policies))"));

    // ---- fixtures

    [Fact]
    public void WithFixtureSwapsASourceAndASinkAtOnce() =>
        Assert.Equal("(true true)",
            OnLinear("""
                (let [seen (atom '())
                      g (flow/with-fixture lin {'src (list 10 20) 'out (fn [x] (swap! seen cons x))})]
                  (list (= (get (get (get g :nodes) 'src) :fn) (list 10 20))
                        (empty? (flow/validate g))))
                """));

    [Fact]
    public void WithFixtureKeepsTheShapeOfTheGraph() =>
        Assert.Equal("true",
            OnLinear("(empty? (flow/diff lin (flow/with-fixture lin {'src (list 10 20) 'out (fn [x] x)})))"));

    // ---- everything keeps the form

    [Fact]
    public void TransformsKeepTheFormOfUntouchedNodes() =>
        Assert.Equal("true",
            OnTriage("""
                (let [g (flow/add-node triage 'extra (flow/sink println) :in 'all)]
                  (= (get (get (get g :nodes) 'enrich) :form) (get (get (get triage :nodes) 'enrich) :form)))
                """));
}
