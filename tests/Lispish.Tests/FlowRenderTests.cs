using Lispish;

namespace Lispish.Tests;

/// <summary>The renderers of flow graphs: ASCII, Mermaid and DOT text, which are pure functions of the graph data.</summary>
public class FlowRenderTests
{
    private const string Classes = """
          classDef idle fill:#eee,stroke:#999,color:#333
          classDef running fill:#cfe8ff,stroke:#2b7bd6,color:#123
          classDef blocked fill:#ffe9b3,stroke:#d69a00,color:#432
          classDef failed fill:#ffc9c9,stroke:#d62b2b,color:#400
          classDef done fill:#d4f2d4,stroke:#2b9a2b,color:#042
        """;

    internal const string Prelude = """
        (defn add [graph id descriptor & refs]
          (flow/append-node graph id (flow/node descriptor refs {:id id})))
        (defn fn1 [x] x)

        (def linear
          (-> (flow/graph 'orders-etl)
              (add 'orders-queue (flow/source (list 1)))
              (add 'parse-order (flow/map fn1 :parallel 4) 'orders-queue)
              (add 'valid? (flow/filter fn1) 'parse-order)
              (add 'batch (flow/batch 100) 'valid?)
              (add 'save-batch (flow/each fn1) 'batch)))

        (def triage
          (-> (flow/graph 'triage :defaults {:buffer 64 :on-error :skip})
              (add 'tickets (flow/source fn1))
              (add 'route (flow/split fn1 :ports [:urgent :normal :spam]) 'tickets)
              (add 'enrich (flow/map fn1 :parallel 4) '[route :normal])
              (add 'all (flow/merge) '[route :urgent] '(enrich :buffer 10 :slide))
              (add 'store (flow/sink fn1) 'all)
              (add 'drop-spam (flow/each fn1) '[route :spam])))

        (def enrichment
          (-> (flow/graph 'enrichment :inputs {:in 'lookup} :outputs {:out 'normalise})
              (add 'lookup (flow/map fn1 :parallel 8))
              (add 'normalise (flow/map fn1) 'lookup)))

        (def outer
          (-> (flow/graph 'outer)
              (add 'tickets (flow/source fn1))
              (add 'enrich (flow/subflow enrichment) 'tickets)
              (add 'store (flow/sink fn1) 'enrich)))

        (def running
          {:name 'orders-etl :status :running :at 0 :graph linear
           :nodes {'orders-queue {:state :running :workers [1 1] :in 0 :out 12}
                   'parse-order {:state :running :workers [2 4] :in 12 :out 10}
                   'valid? {:state :blocked-on-put :workers [1 1] :in 10 :out 6}
                   'batch {:state :blocked-on-take :workers [1 1] :in 6 :out 0}
                   'save-batch {:state :done :workers [0 1] :in 0 :out 0}}
           :edges [{:from 'orders-queue :port nil :to 'parse-order :depth 16 :cap 16}
                   {:from 'parse-order :port nil :to 'valid? :depth 3 :cap 16}
                   {:from 'valid? :port nil :to 'batch :depth 0 :cap nil}
                   {:from 'batch :port nil :to 'save-batch :depth 0 :cap 16}]})
        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(Prelude + "\n" + source)) result = evaluator.Eval(expression);
        return result is StringValue s ? s.Value : result.ToSyntax();
    }

    private static string Lines(params string[] lines) => string.Join("\n", lines);

    // ---- the linear example of the specification

    [Fact]
    public void ALinearGraphIsOneLineOfAscii() =>
        Assert.Equal(
            "orders-queue (source) --> parse-order (map x4) --> valid? (filter) --> batch (batch 100) --> save-batch (each)",
            Eval("(flow/->ascii linear)"));

    private const string Documented = """
        (def documented
          (-> (flow/graph 'd)
              (flow/append-node 'src (flow/node (flow/source (list 1)) '() {:id 'src :doc "Where the numbers come from. Not the other place."}))
              (flow/append-node 'out (flow/node (flow/sink fn1) '(src) {:id 'out}))))
        """;

    [Fact]
    public void AMermaidNodeShowsTheFirstSentenceOfItsDocstring()
    {
        var text = Eval(Documented + "(flow/->mermaid documented)");
        Assert.Contains("src([\"<b>src</b><br/><i>source</i><br/>Where the numbers<br/>come from.\"])", text);
        Assert.DoesNotContain("Not the other place", text);
        Assert.Contains("out[[\"<b>out</b><br/><i>sink</i>\"]]", text);
    }

    [Fact]
    public void ADotNodeShowsItsDocstringAndHasItAsATooltip()
    {
        var text = Eval(Documented + "(flow/->dot documented)");
        Assert.Contains("tooltip=\"Where the numbers come from. Not the other place.\"", text);
        Assert.Contains("Where the numbers\\ncome from.", text);
    }

    [Fact]
    public void ALinearGraphAsMermaid() =>
        Assert.Equal(Lines(
            "flowchart LR",
            "  n_orders_queue([\"<b>orders-queue</b><br/><i>source</i>\"])",
            "  n_parse_order[\"<b>parse-order</b><br/><i>map x4</i>\"]",
            "  n_valid_q[\"<b>valid?</b><br/><i>filter</i>\"]",
            "  n_batch[\"<b>batch</b><br/><i>batch 100</i>\"]",
            "  n_save_batch[\"<b>save-batch</b><br/><i>each</i>\"]",
            "  n_orders_queue --> n_parse_order",
            "  n_parse_order --> n_valid_q",
            "  n_valid_q --> n_batch",
            "  n_batch --> n_save_batch",
            Classes), Eval("(flow/->mermaid linear)"));

    [Fact]
    public void ALinearGraphAsDot() =>
        Assert.Equal(Lines(
            "digraph \"orders-etl\" {",
            "  rankdir=LR;",
            "  node [shape=box];",
            "  \"orders-queue\" [label=\"orders-queue\\nsource\" shape=ellipse];",
            "  \"parse-order\" [label=\"parse-order\\nmap x4\" shape=box];",
            "  \"valid?\" [label=\"valid?\\nfilter\" shape=box];",
            "  \"batch\" [label=\"batch\\nbatch 100\" shape=box];",
            "  \"save-batch\" [label=\"save-batch\\neach\" shape=box];",
            "  \"orders-queue\" -> \"parse-order\";",
            "  \"parse-order\" -> \"valid?\";",
            "  \"valid?\" -> \"batch\";",
            "  \"batch\" -> \"save-batch\";",
            "}"), Eval("(flow/->dot linear)"));

    // ---- the branching example

    [Fact]
    public void ABranchingGraphIsABlockPerNodeInAscii() =>
        Assert.Equal(Lines(
            "tickets (source)",
            "  --> route",
            "route (split :urgent :normal :spam)",
            "  [:normal] --> enrich",
            "  [:urgent] --> all",
            "  [:spam] --> drop-spam",
            "enrich (map x4)",
            "  --> all [slide 10]",
            "all (merge)",
            "  --> store",
            "store (sink)",
            "drop-spam (each)"), Eval("(flow/->ascii triage)"));

    [Fact]
    public void ABranchingGraphAsMermaid() =>
        Assert.Equal(Lines(
            "flowchart LR",
            "  n_tickets([\"<b>tickets</b><br/><i>source</i>\"])",
            "  n_route{\"<b>route</b><br/><i>split :urgent :normal :spam</i>\"}",
            "  n_enrich[\"<b>enrich</b><br/><i>map x4</i>\"]",
            "  n_all((\"<b>all</b><br/><i>merge</i>\"))",
            "  n_store[[\"<b>store</b><br/><i>sink</i>\"]]",
            "  n_drop_spam[\"<b>drop-spam</b><br/><i>each</i>\"]",
            "  n_tickets --> n_route",
            "  n_route -->|normal| n_enrich",
            "  n_route -->|urgent| n_all",
            "  n_enrich -->|slide 10| n_all",
            "  n_all --> n_store",
            "  n_route -->|spam| n_drop_spam",
            Classes), Eval("(flow/->mermaid triage)"));

    [Fact]
    public void ABranchingGraphAsDot() =>
        Assert.Equal(Lines(
            "digraph \"triage\" {",
            "  rankdir=LR;",
            "  node [shape=box];",
            "  \"tickets\" [label=\"tickets\\nsource\" shape=ellipse];",
            "  \"route\" [label=\"route\\nsplit :urgent :normal :spam\" shape=diamond];",
            "  \"enrich\" [label=\"enrich\\nmap x4\" shape=box];",
            "  \"all\" [label=\"all\\nmerge\" shape=circle];",
            "  \"store\" [label=\"store\\nsink\" shape=box3d];",
            "  \"drop-spam\" [label=\"drop-spam\\neach\" shape=box];",
            "  \"tickets\" -> \"route\";",
            "  \"route\" -> \"enrich\" [label=\"normal\"];",
            "  \"route\" -> \"all\" [label=\"urgent\"];",
            "  \"enrich\" -> \"all\" [label=\"slide 10\"];",
            "  \"all\" -> \"store\";",
            "  \"route\" -> \"drop-spam\" [label=\"spam\"];",
            "}"), Eval("(flow/->dot triage)"));

    [Fact]
    public void AnEdgeWithAPortAndABufferJoinsThemWithAComma() =>
        Assert.Contains("n_route -->|normal, drop 5| n_enrich", Eval("""
            (flow/->mermaid (-> (flow/graph 'g)
                                (add 'route (flow/split fn1 :ports [:normal]))
                                (add 'enrich (flow/map fn1) '([route :normal] :buffer 5 :drop))))
            """));

    [Fact]
    public void APlainBufferIsLabelledBuf() =>
        Assert.Contains("n_a -->|buf 3| n_b", Eval("""
            (flow/->mermaid (-> (flow/graph 'g) (add 'a (flow/source fn1)) (add 'b (flow/map fn1) '(a :buffer 3))))
            """));

    // ---- snapshots

    [Fact]
    public void ASnapshotAddsClassesAndOccupancyToMermaid() =>
        Assert.Equal(Lines(
            "flowchart LR",
            "  n_orders_queue([\"<b>orders-queue</b><br/><i>source</i>\"]):::running",
            "  n_parse_order[\"<b>parse-order</b><br/><i>map x4</i>\"]:::running",
            "  n_valid_q[\"<b>valid?</b><br/><i>filter</i>\"]:::blocked",
            "  n_batch[\"<b>batch</b><br/><i>batch 100</i>\"]:::blocked",
            "  n_save_batch[\"<b>save-batch</b><br/><i>each</i>\"]:::done",
            "  n_orders_queue -->|16/16| n_parse_order",
            "  n_parse_order -->|3/16| n_valid_q",
            "  n_valid_q -->|0/*| n_batch",
            "  n_batch -->|0/16| n_save_batch",
            Classes), Eval("(flow/->mermaid running :key false)"));

    [Fact]
    public void ASnapshotHasAKeyToTheColoursInMermaid_InAColumnBeforeTheFlowWhichIsABlockOfItsOwn()
    {
        var text = Eval("(flow/->mermaid running)");
        Assert.StartsWith("flowchart LR\n  subgraph zkey[\"Key\"]\n    direction TB\n", text);
        Assert.Contains("    zkey_idle[\"<b>idle</b><br/><i>not started</i>\"]:::idle", text);
        Assert.Contains("    zkey_blocked[\"<b>blocked</b><br/><i>waiting to put or take</i>\"]:::blocked", text);
        Assert.Contains("    zkey_idle ~~~ zkey_running ~~~ zkey_blocked ~~~ zkey_failed ~~~ zkey_done\n  end\n  subgraph zflow[\"Flow\"]\n    direction LR\n", text);
        Assert.Contains("    n_orders_queue([\"<b>orders-queue</b><br/><i>source</i>\"]):::running\n", text);
        Assert.Contains("    n_parse_order -->|3/16| n_valid_q\n", text);
        Assert.Contains("  end\n  zkey ~~~ zflow\n  classDef idle", text);
        Assert.Equal(Eval("(flow/->mermaid running :key true)"), text);
    }

    [Fact]
    public void AGraphThatIsNotASnapshotHasNoKey()
    {
        Assert.DoesNotContain("zkey", Eval("(flow/->mermaid linear)"));
        Assert.DoesNotContain("cluster_key", Eval("(flow/->dot linear)"));
        Assert.DoesNotContain("not started", Eval("(flow/->svg linear)"));
    }

    [Fact]
    public void TheKeyCanBeLeftOutWithTheOptionKeyFalse()
    {
        Assert.DoesNotContain("zkey", Eval("(flow/->mermaid running :key false)"));
        Assert.DoesNotContain("cluster_key", Eval("(flow/->dot running :key false)"));
        Assert.DoesNotContain("not started", Eval("(flow/->svg running :key false)"));
    }

    [Fact]
    public void ASnapshotHasAKeyInDotAndSvgToo()
    {
        var dot = Eval("(flow/->dot running)");
        Assert.Contains("subgraph \"cluster_key\" {", dot);
        Assert.Contains("\"key: running\" [label=\"running\\nworking\" shape=box style=filled fillcolor=\"#cfe8ff\"];", dot);
        var svg = Eval("(flow/->svg running)");
        Assert.Contains(">failed</text>", svg);
        Assert.Contains("<title>blocked: waiting to put or take</title>", svg);
    }

    [Fact]
    public void ANodeThatTheSnapshotDoesNotMentionIsIdle() =>
        Assert.Contains("n_a([\"<b>a</b><br/><i>source</i>\"]):::idle", Eval("""
            (flow/->mermaid {:status :created :graph (add (flow/graph 'g) 'a (flow/source fn1)) :nodes {} :edges []})
            """));

    [Fact]
    public void OccupancyFollowsAnEdgeLabelAfterASemicolon() =>
        Assert.Contains("n_a -->|\"slide 4; 2/4\"| n_b", Eval("""
            (flow/->mermaid {:status :running
                             :graph (-> (flow/graph 'g) (add 'a (flow/source fn1)) (add 'b (flow/map fn1) '(a :buffer 4 :slide)))
                             :nodes {}
                             :edges [{:from 'a :port nil :to 'b :depth 2 :cap 4}]})
            """));

    [Fact]
    public void ASnapshotFillsTheNodesInDot()
    {
        var dot = Eval("(flow/->dot running)");
        Assert.Contains("\"parse-order\" [label=\"parse-order\\nmap x4\" shape=box style=filled fillcolor=\"#cfe8ff\"];", dot);
        Assert.Contains("\"valid?\" [label=\"valid?\\nfilter\" shape=box style=filled fillcolor=\"#ffe9b3\"];", dot);
        Assert.Contains("\"parse-order\" -> \"valid?\" [label=\"3/16\"];", dot);
    }

    [Fact]
    public void ASnapshotAddsStateAndCountsToAsciiNodes()
    {
        var ascii = Eval("(flow/->ascii running)");
        Assert.Contains("parse-order (map x4) [running 2/4 in=12 out=10]", ascii);
        Assert.Contains("valid? (filter) [blocked-on-put 1/1 in=10 out=6]", ascii);
        Assert.Contains("--(3/16)-->", ascii);
    }

    [Fact]
    public void ASnapshotOfABranchingGraphAddsOccupancyToEdgeLines() =>
        Assert.Equal(Lines(
            "a (source) [idle in=0 out=0]",
            "  --> b [slide 4] (2/4)",
            "  --> c",
            "b (each) [idle in=0 out=0]",
            "c (each)"),
            Eval("""
            (flow/->ascii {:status :running
                           :graph (-> (flow/graph 'g)
                                      (add 'a (flow/source fn1))
                                      (add 'b (flow/each fn1) '(a :buffer 4 :slide))
                                      (add 'c (flow/each fn1) 'a))
                           :nodes {'a {:state :idle :in 0 :out 0} 'b {:state :idle :in 0 :out 0}}
                           :edges [{:from 'a :port nil :to 'b :depth 2 :cap 4}]})
            """));

    // ---- ids, escaping

    [Theory]
    [InlineData("valid?", "n_valid_q")]
    [InlineData("save-batch", "n_save_batch")]
    [InlineData("a.b", "n_a_b")]
    [InlineData("done!", "n_done_x")]
    [InlineData("f*", "n_f_s")]
    [InlineData("a->b", "n_a__tob")]
    [InlineData("a<-b", "n_a_from_b")]
    [InlineData("outer/inner", "n_outer__inner")]
    [InlineData("a:b", "n_a_b")]
    [InlineData("a+b=c", "n_a_b_c")]
    public void AMermaidIdIsTheIdSanitised(string id, string expected) =>
        Assert.Equal(expected, Eval($"(flow/mermaid-id (symbol {System.Text.Json.JsonSerializer.Serialize(id)}))"));

    [Fact]
    public void SanitisedIdsThatCollideGetASuffix() =>
        Assert.Equal("n_a_b n_a_b_2 n_a_b_3", Eval("""
            (let [g (-> (flow/graph 'g) (add 'a-b (flow/source fn1)) (add 'a_b (flow/source fn1)) (add 'a.b (flow/source fn1)))
                  ids (flow/mermaid-ids g)]
              (join " " (map (fn [id] (get ids id)) (get g :order))))
            """));

    [Fact]
    public void MermaidTextIsEscaped() =>
        Assert.Contains("n_a[\"<b>say #quot;hi#quot; #lt;b#gt; #amp; #35;1 [x] (y) {z}#96;</b><br/><i>map</i>\"]", Eval("""
            (flow/->mermaid (-> (flow/graph 'g)
                                (add 'a (flow/map fn1 :label "say \"hi\" <b> & #1 [x] (y) {z}`"))))
            """));

    [Fact]
    public void ANewlineInALabelIsALineBreakInMermaid() =>
        Assert.Contains("<b>two<br/>lines</b><br/><i>map", Eval("""
            (flow/->mermaid (-> (flow/graph 'g) (add 'a (flow/map fn1 :label "two\nlines"))))
            """));

    [Fact]
    public void DotStringsEscapeQuotesAndBackslashes() =>
        Assert.Contains("\"a-b\" [label=\"x\\\\y \\\"q\\\"\\nsource\" shape=ellipse];", Eval("""
            (flow/->dot (flow/append-node (flow/graph 'g) (quote a-b)
                                          (flow/node (flow/source fn1 :label "x\\y \"q\"") () {})))
            """));

    [Fact]
    public void MermaidEdgeLabelsAreEscaped() =>
        Assert.Contains("n_p -->|\"a#124;b\"| n_c", Eval("""
            (flow/->mermaid (-> (flow/graph 'g)
                                (add 'p (flow/split fn1 :ports [:a|b]))
                                (add 'c (flow/each fn1) '[p :a|b])))
            """));

    // ---- subflows

    [Fact]
    public void ASubflowIsAClusterInMermaid() =>
        Assert.Equal(Lines(
            "flowchart LR",
            "  n_tickets([\"<b>tickets</b><br/><i>source</i>\"])",
            "  subgraph n_enrich[\"enrich\"]",
            "    n_enrich__lookup[\"<b>lookup</b><br/><i>map x8</i>\"]",
            "    n_enrich__normalise[\"<b>normalise</b><br/><i>map</i>\"]",
            "  end",
            "  n_store[[\"<b>store</b><br/><i>sink</i>\"]]",
            "  n_tickets --> n_enrich__lookup",
            "  n_enrich__lookup --> n_enrich__normalise",
            "  n_enrich__normalise --> n_store",
            Classes), Eval("(flow/->mermaid outer)"));

    [Fact]
    public void ASubflowIsAClusterInDot() =>
        Assert.Equal(Lines(
            "digraph \"outer\" {",
            "  rankdir=LR;",
            "  node [shape=box];",
            "  \"tickets\" [label=\"tickets\\nsource\" shape=ellipse];",
            "  subgraph \"cluster_enrich\" {",
            "    label=\"enrich\";",
            "    \"enrich/lookup\" [label=\"lookup\\nmap x8\" shape=box];",
            "    \"enrich/normalise\" [label=\"normalise\\nmap\" shape=box];",
            "  }",
            "  \"store\" [label=\"store\\nsink\" shape=box3d];",
            "  \"tickets\" -> \"enrich/lookup\";",
            "  \"enrich/lookup\" -> \"enrich/normalise\";",
            "  \"enrich/normalise\" -> \"store\";",
            "}"), Eval("(flow/->dot outer)"));

    [Fact]
    public void ASubflowShowsItsInnerNodesInAscii() =>
        Assert.Equal(
            "tickets (source) --> enrich/lookup (map x8) --> enrich/normalise (map) --> store (sink)",
            Eval("(flow/->ascii outer)"));

    [Fact]
    public void ASnapshotColoursInnerNodesByTheirFullIds() =>
        Assert.Contains("n_enrich__lookup[\"<b>lookup</b><br/><i>map x8</i>\"]:::running", Eval("""
            (flow/->mermaid {:status :running :graph outer :edges []
                             :nodes {'enrich/lookup {:state :running :in 1 :out 0}}})
            """));

    [Fact]
    public void ASnapshotOccupancyOnAnEdgeIntoASubflowIsKeyedByTheInnerNode() =>
        Assert.Contains("n_tickets -->|3/16| n_enrich__lookup", Eval("""
            (flow/->mermaid {:status :running :graph outer :nodes {}
                             :edges [{:from 'tickets :port nil :to 'enrich/lookup :depth 3 :cap 16}]})
            """));

    [Fact]
    public void ASubflowWithNoPortsLandsEdgesOnItsFirstAndLastNodes()
    {
        const string graph = """
            (flow/->%s (-> (flow/graph 'g)
                           (add 'a (flow/source fn1))
                           (add 'sub (flow/subflow (-> (flow/graph 'inner) (add 'x (flow/map fn1)) (add 'y (flow/map fn1) 'x))) 'a)
                           (add 'b (flow/sink fn1) 'sub)))
            """;
        Assert.Equal("a (source) --> sub/x (map) --> sub/y (map) --> b (sink)", Eval(graph.Replace("%s", "ascii")));
        var dot = Eval(graph.Replace("%s", "dot"));
        Assert.Contains("\"a\" -> \"sub/x\";", dot);
        Assert.Contains("\"sub/y\" -> \"b\";", dot);
    }

    [Fact]
    public void ASubflowWithoutNodesIsDrawnAsANode() =>
        Assert.Equal("a (source) --> sub (subflow) --> b (sink)", Eval("""
            (flow/->ascii (-> (flow/graph 'g)
                              (add 'a (flow/source fn1))
                              (add 'sub (flow/subflow (flow/graph 'empty)) 'a)
                              (add 'b (flow/sink fn1) 'sub)))
            """));

    [Fact]
    public void RegisteringTheSameDisplayAgainDoesNotRepeatIt() =>
        Assert.Equal("1", Eval("""
            (let [f (fn [x] {"text/plain" "y"})]
              (register-display! string? f)
              (register-display! string? f)
              (str (count (filter (fn [h] (equals (second h) f)) (deref %display-hooks)))))
            """));

    // ---- degenerate and large graphs, determinism

    [Fact]
    public void AnEmptyGraphRendersJustItsFrame()
    {
        Assert.Equal("", Eval("(flow/->ascii (flow/graph 'nothing))"));
        Assert.Equal("flowchart LR\n" + Classes, Eval("(flow/->mermaid (flow/graph 'nothing))"));
        Assert.Equal("digraph \"nothing\" {\n  rankdir=LR;\n  node [shape=box];\n}", Eval("(flow/->dot (flow/graph 'nothing))"));
    }

    [Fact]
    public void TheOrderOfTheNodesMapDoesNotMatter() =>
        Assert.Equal("true", Eval("""
            (let [shuffled (assoc triage :nodes (reduce (fn [m id] (assoc m id (get (get triage :nodes) id)))
                                                        {} (reverse (get triage :order))))]
              (and (= (flow/->ascii triage) (flow/->ascii shuffled))
                   (= (flow/->mermaid triage) (flow/->mermaid shuffled))
                   (= (flow/->dot triage) (flow/->dot shuffled))
                   (= (flow/->mermaid triage) (flow/->mermaid triage))))
            """));

    [Fact]
    public void AGraphOfFortyNodesRendersInAllThreeForms() =>
        Assert.Equal("true", Eval("""
            (let [g (reduce (fn [g i]
                              (add g (symbol (str "n" i)) (flow/map fn1) (symbol (str "n" (- i 1)))))
                            (add (flow/graph 'big) 'n0 (flow/source fn1))
                            (range 1 40))
                  g (add g 'end (flow/sink fn1) 'n39)
                  fan (reduce (fn [g i] (add g (symbol (str "m" i)) (flow/each fn1) 'src))
                              (add (flow/graph 'fan) 'src (flow/mult))
                              (range 0 39))
                  fan (add fan 'extra (flow/each fn1) 'src)]
              (and (= 41 (count (get g :order)))
                   (= 41 (count (.Split (flow/->ascii g) " --> ")))
                   (= 87 (count (.Split (flow/->mermaid g) "\n")))
                   (> (count (.Split (flow/->dot g) "\n")) 80)
                   (= 81 (count (.Split (flow/->ascii fan) "\n")))
                   (> (count (.Split (flow/->mermaid fan) "\n")) 80)))
            """));

    // ---- showing a graph

    [Fact]
    public void AGraphIsDisplayedAsMermaidWithAnAsciiFallback()
    {
        using var evaluator = new Evaluator();
        foreach (var expression in Parser.ParseAll(Prelude)) evaluator.Eval(expression);
        var display = evaluator.DisplayOf(evaluator.Eval(Parser.ParseAll("linear").Single()));

        Assert.NotNull(display);
        Assert.Equal(["text/plain", "text/vnd.mermaid", "image/svg+xml"], display.Bundle.Select(b => b.Key));
        Assert.StartsWith("<svg ", display.Bundle[2].Value);
        Assert.StartsWith("orders-queue (source) --> parse-order", display.PlainText);
        Assert.StartsWith("flowchart LR", display.Bundle[1].Value);
    }

    [Fact]
    public void ASnapshotIsDisplayedToo()
    {
        using var evaluator = new Evaluator();
        foreach (var expression in Parser.ParseAll(Prelude)) evaluator.Eval(expression);
        var display = evaluator.DisplayOf(evaluator.Eval(Parser.ParseAll("running").Single()));

        Assert.NotNull(display);
        Assert.Contains(":::running", display.Bundle[1].Value);
    }

    [Theory]
    [InlineData("{:a 1}")]
    [InlineData("{:name 'x :nodes {}}")]
    [InlineData("(list 1 2)")]
    public void OtherValuesAreNotDisplayedAsGraphs(string source)
    {
        using var evaluator = new Evaluator();
        Assert.Null(evaluator.DisplayOf(evaluator.Eval(Parser.ParseAll(source).Single())));
    }

    private const string Orphaned = """
        (def pair-of (-> (flow/graph 'p)
                         (flow/append-node 'xs (flow/node (flow/source (list 1)) '() {:id 'xs}))
                         (flow/append-node 'zs (flow/node (flow/sink println) '(xs) {:id 'zs}))))
        (def zs (get (get pair-of :nodes) 'zs))
        (def orphaned
          (assoc pair-of :nodes (assoc (get pair-of :nodes) 'zs (assoc zs :in [(assoc (first (get zs :in)) :from 'gone)]))))

        """;

    [Theory]
    [InlineData("(flow/->ascii orphaned)")]
    [InlineData("(flow/->mermaid orphaned)")]
    [InlineData("(flow/->dot orphaned)")]
    [InlineData("(flow/->svg orphaned)")]
    public void AnEdgeFromANodeThatIsNotThereIsNotDrawn(string draw)
    {
        var text = FlowSvgTests.Eval(Orphaned + draw);
        Assert.Contains("zs", text);
        Assert.DoesNotContain("gone", text);
        Assert.DoesNotContain("   --> ", text);
        Assert.DoesNotContain("class=\"edge\"", text);
    }

    [Theory]
    [InlineData("flow/->ascii")]
    [InlineData("flow/->mermaid")]
    [InlineData("flow/->dot")]
    [InlineData("flow/->svg")]
    public void ALabelThatIsAKeywordIsDrawn(string draw)
    {
        var text = FlowSvgTests.Eval($"""
            (flow labelled
              (xs (flow/source (list 1 2) :label :numbers))
              (zs (flow/sink println) :in xs))
            ({draw} labelled)
            """);
        Assert.Contains(":numbers", text);
    }
}
