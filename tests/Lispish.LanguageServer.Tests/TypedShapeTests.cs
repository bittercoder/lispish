using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>What is checked and completed on a call of a macro whose shape says the types of its parts.</summary>
[LooseByDefault]
public class TypedShapeTests
{
    private const string Uri = "file:///shapes.lsp";

    private const string Macros = """
        (defrecord Order [(total :type Decimal) (note :type (or String nil))])
        (defmacro my-when-let [[name value] & body]
          (declare (shape [(:binding name T) (:expr value (or T nil))] & (:body body R)
                          (:forall [T R]) (:returns (or R nil))))
          `(when-let [~name ~value] ~@body))
        (defmacro my-for [bindings body]
          (declare (shape (:in-turn (:binding x T) (:expr items (Seq T)) :when :let :while)
                          (:body body R) (:forall [T R]) (:returns (Seq R))))
          `(for ~bindings ~body))
        (defmacro anaphoric [value & body]
          (declare (shape (:expr value T) & (:body body R) (:introduces it T) (:forall [T R])))
          `(let [~'it ~value] ~@body))
        (defmacro checked [order & body]
          (declare (shape (:expr order (or Order nil)) & (:body body R :when order) (:forall [R])))
          `(when (some? ~order) ~@body))
        (defmacro defhandler [name [arg type] & body]
          (declare (shape (:define name :function (fn [T] R)) [(:binding arg T) (:type T)]
                          & (:body body R) (:forall [T R])))
          `(defn ~name [~arg] ~@body))

        """;

    private static List<(string Message, int Line)> Problems(string code)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, Macros + code);
        var lines = Macros.Count(c => c == '\n');
        return client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (int)d!["severity"]! <= 2)
            .Select(d => ((string)d!["message"]!, (int)d["range"]!["start"]!["line"]! - lines))
            .ToList();
    }

    [Theory]
    [InlineData("(defn f [(o :type (or Order nil))] (my-when-let [x o] (:total x)))")]
    [InlineData("(defn f [(os :type (List Order))] (my-for [o os :when (> (:total o) 100M)] (:total o)))")]
    [InlineData("(defn f [(os :type (List Order))] (for [o os] (:total o)))")]
    [InlineData("(defn f [(o :type Order)] (anaphoric o (:total it)))")]
    [InlineData("(defn f [(o :type (or Order nil))] (checked o (:total o)))")]
    [InlineData("(defhandler show [o Order] (:total o))\n(defn f [(o :type Order)] (show o))")]
    public void WhatFitsHasNoProblem(string code) => Assert.Empty(Problems(code));

    [Theory]
    [InlineData("(defn f [(o :type (or Order nil))] (my-when-let [x o] (:nope x)))", "is an Order")]
    [InlineData("(defn f [(os :type (List Order))] (my-for [o os] (:nope o)))", "is an Order")]
    [InlineData("(defn f [(os :type (List Order))] (for [o os] (:nope o)))", "is an Order")]
    [InlineData("(defn f [(os :type (List Order))] (for [o os p [o]] (:nope p)))", "is an Order")]
    [InlineData("(defn f [(o :type Order)] (anaphoric o (:nope it)))", "is an Order")]
    [InlineData("(defn f [] (my-for [o 5] o))", "Give items a value")]
    [InlineData("(defn f [] (for [o 5] o))", "Give collection a value")]
    [InlineData("(defn f [] (dotimes [i \"ten\"] i))", "Give n a value")]
    [InlineData("(defn g [(s :type String)] s)\n(defn f [(os :type (List Order))] (g (my-for [o os] (:total o))))", "Give s a value")]
    [InlineData("(defhandler show [o Order] (:total o))\n(defn f [] (show 5))", "Give o a value")]
    [InlineData("(defn g [(s :type String)] s)\n(defhandler total [o Order] (:total o))\n(defn f [(o :type Order)] (g (total o)))", "Give s a value")]
    public void WhatDoesNotFitIsReportedOnTheWrittenCall(string code, string message)
    {
        var found = Problems(code);
        Assert.True(found.Count == 1 && found[0].Message.Contains(message), $"{code}: {string.Join(" | ", found)}");
    }

    [Theory]
    [InlineData("(defn f [(os :type (List Order))] (my-for [o os] (:^)))")]
    [InlineData("(defn f [(os :type (List Order))] (my-for [o os] (:^")]
    [InlineData("(defn f [(o :type Order)] (anaphoric o (:^)))")]
    [InlineData("(defn f [(o :type Order)] (anaphoric o (:^")]
    public void KeysAreOfferedForWhatTheShapeBinds(string marked)
    {
        var at = new ReferencesTests.Marked(Macros + marked);
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, at.Text);
        var items = client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(at.Line, at.Character)
        })["result"]!["items"]!.AsArray();
        Assert.Contains(":total", items.Select(i => (string)i!["label"]!));
    }

    [Fact]
    public void AnExampleThatItsShapesTypesRefuseIsReportedOnTheExample()
    {
        var found = Assert.Single(Problems("""
            (defmacro shout [word]
              (declare (shape (:expr word String) (:example (shout 5))))
              `(str ~word "!"))
            """));
        Assert.Contains("is an Integer", found.Message);
        Assert.Equal(1, found.Line);
    }

    [Fact]
    public void StrictModeAsksNothingOfAnExamplesStandInNames()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, """
            (language :types :strict)
            (defmacro shout [word]
              (declare (shape (:expr word Integer) (:example (shout (inc (first items))))))
              `(+ ~word 1))
            """);
        Assert.DoesNotContain(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray(),
            d => (int)d!["severity"]! <= 2);
    }

    [Fact]
    public void ATemplateThatItsShapeContradictsIsAWarningOnTheMacro()
    {
        var found = Assert.Single(Problems("""
            (defn needs-number [(n :type Integer)] n)
            (defmacro wrong [word]
              (declare (shape (:expr word String)))
              `(needs-number ~word))
            (defn f [] (wrong "a"))
            """));
        Assert.Contains("the shape of wrong does not agree with its template", found.Message);
        Assert.Equal(1, found.Line);
    }

    [Fact]
    public void AFindingInAnExpansionLandsOnlyOnWhatTheCallerWrote()
    {
        var found = Assert.Single(Problems("""
            (defn needs-number [(n :type Integer)] n)
            (defmacro twice [x] `(+ (needs-number ~x) (needs-number "mine")))
            (defn f [] (twice "a"))
            """));
        Assert.Equal(2, found.Line);
    }


    [Fact]
    public void APlainTypeNameInAShapeStillLetsATemplateBeExpanded()
    {
        var found = Assert.Single(Problems("""
            (defmacro conv [kind value]
              (declare (shape (:type kind) value))
              `(list ~value))
            (defn f [] (conv String (no-such 1)))
            """));
        Assert.Contains("no-such", found.Message);
    }

    [Fact]
    public void ANameInTurnWithNoTypeIsNotTakenToHoldTheCollection() => Assert.Empty(Problems("""
        (defmacro each [bindings body]
          (declare (shape (:in-turn name coll) (:body body R) (:forall [R])))
          `(for ~bindings ~body))
        (defn f [(os :type (List Order))] (each [o os] (:total o)))
        """));

}
