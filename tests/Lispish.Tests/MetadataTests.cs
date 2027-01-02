namespace Lispish.Tests;

/// <summary>defmeta, the (:meta ...) clause and reading what it says.</summary>
public sealed class MetadataTests
{
    private const string Route =
        "(defmeta route \"Serves.\" [(method :type (one-of :get :post)) (path :type String) &key (summary nil :type String)] :on #{:function})\n"
        + "(defmeta tag [(name :type String)] :on #{:parameter :field :record :case :union :enum-value :class :value :macro} :repeats true)\n";

    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Route + code).ToSyntax();
    }

    [Theory]
    [InlineData("(defn f \"d\" (:meta (route :get \"/o\")) [a] a) (:path (meta-of f route))", "\"/o\"")]
    [InlineData("(defn f [a] a) (list (meta-of f route) (meta f))", "(nil nil)")]
    [InlineData("(defn f [(a (:meta (tag \"x\") (tag \"y\")))] a) (map :name (meta-of f.a tag))", "(\"x\" \"y\")")]
    [InlineData("(def x (:meta (since \"1\")) 5) (list x (:version (meta-of x since)))", "(5 \"1\")")]
    [InlineData("(defrecord R (:meta (tag \"r\")) [(id :type Integer (:meta (tag \"i\")))]) (list (count (meta-of R tag)) (count (meta-of R.id tag)) (:id (R 1)))", "(1 1 1)")]
    [InlineData("(defenum E (:meta (since \"1\")) (:a (:meta (tag \"a\"))) :b) (list (:version (meta-of E since)) (count (meta-of E.a tag)))", "(\"1\" 1)")]
    [InlineData("(defunion S (:meta (tag \"u\")) (sq w (:meta (tag \"s\"))) (ci r)) (list (count (meta-of S tag)) (count (meta-of sq tag)) (meta ci) (:w (sq 2)))", "(1 1 nil 2)")]
    [InlineData("(defclass J (:meta (System.Obsolete \"no\") (tag \"c\")) (property T String (:meta (tag \"p\")))) (list (count (meta-of J tag)) (count (meta-of J.T tag)))", "(1 1)")]
    [InlineData("(defn f (:meta (route :get \"/o\")) [] 1) (defn g [] 2) (names :meta route)", "(#<function f>)")]
    [InlineData("(map :name (meta-keys :function))", "(deprecated doc private route since)")]
    [InlineData("(defn f (:meta (doc \"What.\")) [] 1) (doc-string 'f)", "\"(f)\\nReturns Integer.\\nEffect: pure.\\nWhat.\"")]
    [InlineData("(defmacro make [name value] `(def ~name ~value)) (make y (:meta (since \"2\")) 3) (list y (:version (meta-of y since)))", "(3 \"2\")")]
    [InlineData("(defmacro make [& parts] `(do (def ~(first parts) 1))) (make y (:meta (since \"2\"))) (:version (meta-of y since))", "\"2\"")]
    [InlineData("(def v (:meta {:meta 1})) v", "1")]
    [InlineData("(defmacro m [x] (:meta x)) (m {:meta 2})", "2")]
    [InlineData("(defn f [m &optional (v (:meta m))] v) (f {:meta 3})", "3")]
    [InlineData("(defunion Box (:meta (since \"1\")) (Box value)) (:version (meta-of Box since))", "\"1\"")]
    [InlineData("(defn old (:meta (since \"1\")) [] 0) (def other (:meta (since \"2\")) old) (list (:version (meta-of old since)) (:version (meta-of other since)))", "(\"1\" \"2\")")]
    [InlineData("(defclass C (method M [this] int (:meta (since \"1\")) 1) (method M [this (a int)] int (:meta (since \"1\")) a)) (:version (meta-of C.M since))", "\"1\"")]
    [InlineData("(defenum E :a) (defunion U (one x) (two y)) (list (meta E) (meta U) (meta-of U since))", "(nil nil nil)")]
    [InlineData("(defunion S (:meta (tag \"u\")) (sq w) (ci r)) (map :name (names :meta tag))", "(S)")]
    public void Metadata_is_kept_and_read(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(defn f (:meta (rout :get \"/o\")) [] 1)", "no metadata key is named rout")]
    [InlineData("(def x (:meta (route :get \"/o\")) 1)", "route cannot go on a value")]
    [InlineData("(defn f (:meta (route :get \"/o\") (route :get \"/o\")) [] 1)", "route is written twice")]
    [InlineData("(defn f (:meta (route :get (str 1))) [] 1)", "a value of metadata has to be written out, got (str 1)")]
    [InlineData("(defmacro m [] 1) (m (:meta (since \"1\")))", "m: its expansion defines nothing, so (:meta ...) has nowhere to go")]
    [InlineData("(defmacro m [] `(do (def a 1) (def b 2))) (m (:meta (since \"1\")))", "m: its expansion defines several things, so (:meta ...) has nowhere to go")]
    [InlineData("(defmeta t [] :on #{:fnction})", "defmeta: unknown target :fnction")]
    [InlineData("(defmeta t [])", "defmeta expects (defmeta name [doc] [parameter...] :on #{:function ...} [:repeats true])")]
    public void Metadata_that_is_wrong_fails(string code, string message) =>
        Assert.Equal(message, Assert.Throws<EvalException>(() => Run(code)).Detail);
}
