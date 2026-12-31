using Lispish.LanguageServer;

namespace Lispish.Tests;

public sealed class UnknownMemberCheckTests
{
    private static IReadOnlyList<Finding> Check(string source) =>
        Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source);

    [Theory]
    [InlineData("(defclass A (:attributes (System.SerializableAttribute)))")]
    [InlineData("(definterface I (:attributes (System.SerializableAttribute)))")]
    [InlineData("(def x (reify (:attributes (System.SerializableAttribute))))")]
    [InlineData("(defclass A (method M [this] int (:attributes (System.ObsoleteAttribute)) 1))")]
    [InlineData("(defclass A (method M [this (x int (:attributes (System.ParamArrayAttribute)))] int x))")]
    [InlineData("(defclass A (field F int (:attributes (System.ObsoleteAttribute))))")]
    [InlineData("(defclass A (property P int (:attributes (System.ObsoleteAttribute)) get))")]
    [InlineData("(defclass A (constructor [this] (:attributes (System.ObsoleteAttribute)) 1))")]
    [InlineData("(definterface I (M [this] int (:attributes (System.ObsoleteAttribute))))")]
    [InlineData("(definterface I (M [this] int (:attributes (System.ObsoleteAttribute)) 1))")]
    [InlineData("(defendpoints E (:attributes (System.SerializableAttribute)) (get \"/a\" [] string \"x\"))")]
    [InlineData("(defendpoints E (get \"/a\" [] string (:attributes (System.ObsoleteAttribute)) \"x\"))")]
    public void Old_attributes_are_an_error_with_a_fix_that_writes_meta(string source)
    {
        var found = Assert.Single(Check(source), f => f.Code == "bad-form");

        Assert.Equal(1, found.Severity);
        var edit = Assert.Single(Assert.Single(found.Fixes).Edits);
        var mended = source[..edit.Start] + edit.Text + source[edit.End..];
        Assert.Equal(source.Replace(":attributes", ":meta"), mended);
    }

    [Theory]
    [InlineData("(defclass A (wat B))")]
    [InlineData("(defclass A (:implments System.IDisposable))")]
    [InlineData("(defclass A (:implements System.IDisposable (methd Dispose [this] System.Void nil)))")]
    [InlineData("(defclass A (property P int (gte [this] 1)))")]
    [InlineData("(defclass A (event E System.Action (ad [this h] 1)))")]
    [InlineData("(definterface I (wat))")]
    [InlineData("(reify (static A [] int 1))")]
    [InlineData("(defrecord R [a] (:members (methd M [this] int 1)))")]
    [InlineData("(defunion U (A x) (:members (methd M [this] int 1)))")]
    [InlineData("(defunion U (A x) (:memebrs (method M [this] int 1)))")]
    [InlineData("(defserver s (init [] 0) (cal :get n (reply n n)))")]
    [InlineData("(defendpoints E (gett \"/a\" [] string \"x\"))")]
    public void An_unknown_member_is_reported_without_running(string source) =>
        Assert.Single(Check(source), f => f.Code == "bad-form");

    // Text being typed, which must not stop the check.
    [Theory]
    [InlineData("(defclass A (field))")]
    [InlineData("(defclass A (field F))")]
    [InlineData("(defserver)")]
    [InlineData("(defendpoints)")]
    public void A_half_written_form_is_checked(string source) => Check(source);

    [Theory]
    [InlineData("(defclass A ())")]
    [InlineData("(defclass A (:closed true))")]
    [InlineData("(definterface I (field F int))")]
    [InlineData("(reify (field F int))")]
    [InlineData("(defclass A (:extends System.Exception) (:extends System.Exception))")]
    public void What_a_run_refuses_of_a_member_is_reported(string source) =>
        Assert.Single(Check(source), f => f.Code == "bad-form");

    [Theory]
    [InlineData("(defclass A (:meta (System.SerializableAttribute)) (:closed))")]
    [InlineData("(defclass A (field F int) (property P int) (constructor [this] (:base) 1))")]
    [InlineData("(definterface I (property P int get) (event E System.Action) (M [this] int) (static N [] int 1))")]
    [InlineData("(defclass A (method M [this m] int (:attributes m) 1))")]
    [InlineData("(defserver s (init [] 0) (call :get n (reply n n)))")]
    [InlineData("(defclass A (method M [this n] object (:attributes (.Data n))))")]
    [InlineData("(defclass A (method M [this n] object (:attributes (Data n))))")]
    public void What_is_a_member_is_not_reported(string source) =>
        Assert.DoesNotContain(Check(source), f => f.Code == "bad-form");
}
