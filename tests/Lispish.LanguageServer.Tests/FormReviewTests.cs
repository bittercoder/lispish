using System.Text.Json.Nodes;
using Lispish.Extension.Tests;

namespace Lispish.LanguageServer.Tests;

/// <summary>Cases of what a form's parts tell an editor, where they are less simple.</summary>
public class FormReviewTests
{
    private const string Uri = "file:///a.lsp";

    // It defines two names that are written in a group, and a third after it.
    private static NativeForm DefThree => new()
    {
        Signature = "(def-three (first second) third)",
        Doc = "Defines three names.",
        Example = "(def-three (a b) c)",
        Parts = [FormPart.Group("names", FormPart.Defines("first"), FormPart.Defines("second")), FormPart.Defines("third")],
        Run = static (context, _) => Step.Value(NilValue.Instance)
    };

    private static Evaluator Make()
    {
        var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        evaluator.DefineForm(OtherForms.DefTwice);
        evaluator.DefineForm(DefThree);
        return evaluator;
    }

    private static JsonNode Ask(string method, string marked)
    {
        var at = new ReferencesTests.Marked(marked);
        using var client = new TestClient(Make);
        client.Initialize();
        client.Open(Uri, at.Text);
        return client.Request(method, ReferencesTests.Params(at, true))["result"]!;
    }

    private static IEnumerable<string?> Outline(string source) =>
        Ask("textDocument/documentSymbol", "^" + source).AsArray().Select(s => (string?)s!["name"]);

    [Theory]
    // A type that a union of types is made of is a use of it, and the union's name is where it is defined.
    [InlineData("(defrecord A (x))\n(defunion-types U ^A)\n", 2)]
    [InlineData("(defunion-types U System.String)\n(define (f) ^U)\n", 2)]
    public void ReferencesSeeTheNamesOfAUnionOfTypes(string marked, int places) =>
        Assert.Equal(places, Ask("textDocument/references", marked).AsArray().Count);

    [Fact]
    public void EveryNameThatAFormDefinesIsInTheOutline() =>
        Assert.Equal(["a", "b", "c"], Outline("(def-three (a b) c)\n"));

    [Fact]
    public void AProgramsOwnDefinitionOfAHostsNameDefinesNothingByTheHostsParts() =>
        Assert.Equal(["def-twice"], Outline("(define (def-twice a b) a)\n(def-twice width 1)\n"));

    [Fact]
    public void SignatureHelpGoesByAProgramsOwnDefinitionOfAHostsName()
    {
        var found = Ask("textDocument/signatureHelp", "(define (for-range a b c) a)\n(for-range 1 :by ^)\n");
        Assert.Equal(2, (int)found["activeParameter"]!);
    }
}
