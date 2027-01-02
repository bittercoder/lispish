using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class ProtocolAndMemberHelpTests
{
    private const string Uri = "file:///a.lsp";

    private const string Shape =
        "(defprotocol shape \"Shapes.\" (area [s] \"The area.\" :returns Integer))\n";

    private static readonly (string, string) Work =
        ("file:///work.lsp", "(module work (export shape area))\n" + Shape);

    private static JsonNode? Request(string method, string textWithCursor, params (string Uri, string Text)[] others)
    {
        var offset = textWithCursor.IndexOf('|');
        var text = textWithCursor.Remove(offset, 1);
        using var client = new TestClient();
        client.Initialize();
        foreach (var other in others) client.Open(other.Uri, other.Text);
        client.Open(Uri, text);
        return client.Request(method, new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(
                text[..offset].Count(c => c == '\n'), offset - (text[..offset].LastIndexOf('\n') + 1))
        })["result"];
    }

    private static string? Hover(string source, params (string, string)[] others) =>
        (string?)Request("textDocument/hover", source, others)?["contents"]?["value"];

    private static string? Label(string source, params (string, string)[] others) =>
        Request("textDocument/signatureHelp", source, others) is { } help
            ? (string?)help["signatures"]![(int)help["activeSignature"]!]!["label"]
            : null;

    [Theory]
    [InlineData(Shape + "(ar|ea 1)")]
    [InlineData("(require work :refer (area))\n(ar|ea 1)")]
    public void HoveringAUseOfAProtocolFunctionSaysWhatItIs(string source)
    {
        var said = Hover(source, Work);

        Assert.Contains("(area s)", said);
        Assert.Contains("function of the protocol shape", said);
        Assert.Contains("The area.", said);
        Assert.Contains("Returns Integer", said);
    }

    [Theory]
    [InlineData(Shape + "(area |")]
    [InlineData("(require work :refer (area))\n(area |")]
    public void AUseOfAProtocolFunctionHasSignatureHelp(string source) =>
        Assert.Equal("(area s)", Label(source, Work));

    [Theory]
    [InlineData("(definterface IShape (Area [this |", "(Area [this parameter...] ReturnType [body...])")]
    [InlineData("(definterface IShape (Area [this] | double))", "(Area [this parameter...] ReturnType [body...])")]
    [InlineData("(definterface IShape (go [this |", "(go [this parameter...] ReturnType [body...])")]
    [InlineData("(definterface IShape (map [this x] |", "(map [this parameter...] ReturnType [body...])")]
    public void AMethodSignatureInAnInterfaceHasHelp(string source, string label) =>
        Assert.Equal(label, Label(source));

    private const string Measured = "(definterface IShape (Area [this x] Integer))\n";

    [Theory]
    [InlineData(Measured + "(defrecord C [a] (:members (:implements IShape (Area |", "(Area [this x] body...)")]
    [InlineData(Measured + "(defunion U (A [a]) (:members (:implements IShape (Area [this x] |", "(Area [this x] body...)")]
    [InlineData(Measured + "(defclass C (:implements IShape (method Area [this |", "(method Area [this x] body...)")]
    [InlineData("(definterface (Box T) (Get [this x] T))\n(defclass C (:implements (Box Integer) (Get |", "(Get [this x] body...)")]
    [InlineData("(definterface Box<T> (Get [this x] T))\n(reify (:implements Box<Integer> (Get |", "(Get [this x] body...)")]
    [InlineData("(defclass C (:implements Missing (go |", "(go [this parameter...] body...)")]
    [InlineData("(defclass C (:extends Missing (method go [this] |", "(method go [this parameter...] body...)")]
    public void AMemberInAClauseHasHelp(string source, string label) => Assert.Equal(label, Label(source));

    [Theory]
    [InlineData("(defclass C (:implements Missing (property Count |")]
    [InlineData("(defclass C (:implements Missing (event Changed |")]
    [InlineData("(definterface (Box T) (Get [this x] T))\n(defclass C (:implements (Box |")]
    public void WhatIsNoMethodIsNotShownAsOne(string source) =>
        Assert.DoesNotContain("this parameter...", Label(source) ?? "");

    [Fact]
    public void ALocalNamedAsAProtocolFunctionIsNotOne() =>
        Assert.DoesNotContain("protocol", Hover(Shape + "(defn f [area] (+ ar|ea 1))") ?? "");

    [Fact]
    public void AFunctionWithNoDescriptionIsNotGivenTheProtocols() =>
        Assert.DoesNotContain("Shapes.", Hover("(defprotocol shape \"Shapes.\" (area [s]))\n(ar|ea 1)"));
}
