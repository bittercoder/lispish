using Lispish;

namespace Lispish.Tests;

/// <summary>The flow graph as data: input references, node and graph values, and the errors for what cannot be built.</summary>
public class FlowGraphTests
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

    // ---- input references

    [Theory]
    [InlineData("'a", "{:from 'a :port nil :into nil :buffer nil :overflow nil}")]
    [InlineData("'#(a :urgent)", "{:from 'a :port :urgent :into nil :buffer nil :overflow nil}")]
    [InlineData("'(a :buffer 10)", "{:from 'a :port nil :into nil :buffer 10 :overflow nil}")]
    [InlineData("'(a :buffer 10 :slide)", "{:from 'a :port nil :into nil :buffer 10 :overflow :slide}")]
    [InlineData("'(a :buffer 0 :block)", "{:from 'a :port nil :into nil :buffer 0 :overflow :block}")]
    [InlineData("'(#(a :urgent) :buffer 5 :drop)", "{:from 'a :port :urgent :into nil :buffer 5 :overflow :drop}")]
    [InlineData("'(a :into :left)", "{:from 'a :port nil :into :left :buffer nil :overflow nil}")]
    [InlineData("'(a :buffer 2 :into :left)", "{:from 'a :port nil :into :left :buffer 2 :overflow nil}")]
    public void AnInputReferenceBecomesAnEdgeMap(string written, string expected) =>
        Assert.Equal("true", Eval($"(= (flow/ref {written}) {expected})"));

    [Fact]
    public void AnEdgeMapIsAlreadyCanonical() =>
        Assert.Equal("true", Eval("(= (flow/ref '(a :buffer 3)) (flow/ref (flow/ref '(a :buffer 3))))"));

    [Fact]
    public void AMapWithOnlyFromIsFilledIn() =>
        Assert.Equal("true", Eval("(= (flow/ref {:from 'a}) (flow/ref 'a))"));

    [Theory]
    [InlineData("(flow/ref '(a :buffer 0 :slide))", "slide")]
    [InlineData("(flow/ref '(a :buffer 0 :drop))", "drop")]
    [InlineData("(flow/ref '(a :slide))", "buffer")]
    [InlineData("(flow/ref '(a :buffer -1))", "buffer")]
    [InlineData("(flow/ref '(a :buffer 2 :wobble))", "wobble")]
    [InlineData("(flow/ref '(a :colour 2))", "colour")]
    [InlineData("(flow/ref '(a :buffer))", "buffer")]
    [InlineData("(flow/ref 42)", "42")]
    [InlineData("(flow/ref '#(a))", "port")]
    [InlineData("(flow/ref '#(a \"x\"))", "port")]
    public void AMalformedReferenceIsRefused(string source, string word) =>
        Assert.Contains(word, Fail(source));

    // ---- nodes

    [Fact]
    public void ANodeTakesItsInputsFromReferences() =>
        Assert.Equal("(a b)", Eval("(map (lambda (e) (get e :from)) (get (flow/node (flow/map inc) '(a #(b :x))) :in))"));

    [Fact]
    public void ANodeKeepsTheKindAndTheOp() =>
        Assert.Equal("(:stage :map)", Eval("(let (n (flow/node (flow/map inc) '(a))) (list (get n :kind) (get n :op)))"));

    [Fact]
    public void ANodeLabelDefaultsToTheIdAndAnOptionOrInfoOverridesIt()
    {
        Assert.Equal("\"m\"", Eval("(get (flow/node (flow/map inc) '(a) {:id 'm}) :label)"));
        Assert.Equal("\"Mapper\"", Eval("(get (flow/node (flow/map inc :label \"Mapper\") '(a) {:id 'm}) :label)"));
    }

    [Fact]
    public void ANodeRecordsWhereAndHowItWasWritten() =>
        Assert.Equal("(\"x.lsp:3\" (flow/map inc))",
            Eval("(let (n (flow/node (flow/map inc) '(a) {:id 'm :loc \"x.lsp:3\" :form '(flow/map inc)})) (list (get n :loc) (get n :form)))"));

    // ---- graphs

    [Fact]
    public void AnEmptyGraphHasEveryKey() =>
        Assert.Equal("(orders #() {} {} #() {} {})",
            Eval("(let (g (flow/graph 'orders)) (list (get g :name) (get g :order) (get g :nodes) (get g :defaults) (get g :policies) (get g :inputs) (get g :outputs)))"));

    [Fact]
    public void AGraphKeepsTheDefaultsItWasGiven() =>
        Assert.Equal("16", Eval("(get (get (flow/graph 'g :defaults {:buffer 16}) :defaults) :buffer)"));

    [Fact]
    public void NodesAreAppendedInOrder() =>
        Assert.Equal("#(src m)", Eval(@"
(let (g (flow/graph 'g)
      g (flow/append-node g 'src (flow/node (flow/source (list 1 2)) '()))
      g (flow/append-node g 'm (flow/node (flow/map inc) '(src))))
  (get g :order))"));

    [Fact]
    public void AppendingDoesNotChangeTheGraphItWasGiven() =>
        Assert.Equal("#()", Eval(@"
(let (g (flow/graph 'g))
  (flow/append-node g 'src (flow/node (flow/source (list 1 2)) '()))
  (get g :order))"));

    [Fact]
    public void ADuplicateIdFailsAtOnceNamingBothPlaces()
    {
        var message = Fail(@"
(let (g (flow/graph 'g)
      g (flow/append-node g 'batch (flow/node (flow/map inc) '() {:loc ""a.lsp:1""}))
      g (flow/append-node g 'batch (flow/node (flow/map inc) '() {:loc ""a.lsp:9""})))
  g)");
        Assert.Contains("flow g:", message);
        Assert.Contains("the id \"batch\" is used by two nodes", message);
        Assert.Contains("a.lsp:1", message);
        Assert.Contains("a.lsp:9", message);
    }

    [Theory]
    [InlineData("defaults")]
    [InlineData("on-error")]
    [InlineData("flow")]
    [InlineData("a/b")]
    public void AReservedIdFailsAtOnce(string id)
    {
        var message = Fail($"(flow/append-node (flow/graph 'g) '{id} (flow/node (flow/map inc) '()))");
        Assert.Contains("cannot be used for a node", message);
        Assert.Contains(id, message);
    }

    [Fact]
    public void AnIdMustBeASymbol() =>
        Assert.Contains("symbol", Fail("(flow/append-node (flow/graph 'g) \"x\" (flow/node (flow/map inc) '()))"));

    [Fact]
    public void FlowInvalidCarriesTheProblems() =>
        Assert.Equal("(:reserved-id)", Eval(@"
(try (flow/append-node (flow/graph 'g) 'flow (flow/node (flow/map inc) '()))
  (catch FlowInvalid e (map (lambda (p) (get p :code)) (.Problems e))))"));
}
