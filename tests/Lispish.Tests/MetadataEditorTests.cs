using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What the editor says, completes and shows of metadata, before anything runs.</summary>
[LooseByDefault]
public sealed class MetadataEditorTests
{
    private const string Route =
        "(defmeta route \"Serves.\" [(method :type (one-of :get :post)) (path :type String)] :on #{:function})\n";

    private static List<string> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Severity <= 2).Select(f => f.Message)
    ];

    [Theory]
    [InlineData(Route + "(defn f (:meta (route :get \"/o\") (since \"1\") (doc \"d\") (private)) [a] a)\n(f 1)")]
    [InlineData("(defmeta tag [] :on #{:parameter :field :enum-value})\n(defrecord R [(id :type Integer (:meta (tag)))])\n(defenum E (:a (:meta (tag))) :b)\n(defn f [(x (:meta (tag)))] x)")]
    [InlineData("(defclass J (:meta (System.Obsolete \"no\") (since \"1\")) (property T String))")]
    [InlineData("(def x (:meta (since \"1\")) 5)\n(defmacro m (:meta (since \"1\")) [a] a)\n(defrecord R (:meta (since \"1\")) [a])")]
    [InlineData("(defmeta owner [(who :type Symbol)] :on #{:function})\n(defn f (:meta (owner somebody)) [] 1)")]
    [InlineData("(defn f [m] (:meta m))\n(def v (:meta {:meta 1}))\n(f v)")]
    [InlineData("(def (n :type Integer) (:meta (since \"1\")) 5)\n(def g (:meta (since \"1\")) (fn [a] a))\n(g n)")]
    public void Metadata_that_is_right_is_not_reported(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData(Route + "(defn f (:meta (rout :get \"/o\")) [] 1)", "no metadata key is named rout")]
    [InlineData(Route + "(def x (:meta (route :get \"/o\")) 1)", "this cannot go on a value")]
    [InlineData(Route + "(defn f (:meta (route :get \"/o\") (route :get \"/p\")) [] 1)", "route is already given")]
    [InlineData(Route + "(defn f (:meta (route :put \"/o\")) [] 1)", "method cannot be ")]
    [InlineData(Route + "(defn f (:meta (route :get (str 1))) [] 1)", "this would have to be run")]
    [InlineData("(defmeta tag [] :on #{:fnction})", "metadata cannot go on this")]
    public void Metadata_that_is_wrong_is_reported(string source, string message) =>
        Assert.Contains(message, Assert.Single(Found(source)));
}
