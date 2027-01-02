namespace Lispish.Tests;

public class RecordClassTests
{
    private const string Definitions = """
        (defrecord book [title (pages :type Integer)])
        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(Definitions + source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static string Fails(string source) => Assert.Throws<EvalException>(() => Eval(source)).Detail;

    [Theory]
    [InlineData("(:title (book \"Dune\" 412))", "\"Dune\"")]
    [InlineData("(:pages (book \"Dune\" 412))", "412")]
    [InlineData("(:subtitle (book \"Dune\" 412) \"none\")", "\"none\"")]
    [InlineData("(map :pages [(book \"Dune\" 412)])", "(412)")]
    [InlineData("(let [{:keys [title pages]} (book \"Dune\" 412)] [title pages])", "[\"Dune\" 412]")]
    public void FieldsAreReadByKeyword(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void AKeywordThatIsNoFieldIsAnError() =>
        Assert.Equal(":titel: book has no field :titel", Fails("(:titel (book \"Dune\" 412))"));

    [Fact]
    public void ThereAreNoReaders() => Assert.StartsWith("Unbound symbol", Fails("(book-title (book \"Dune\" 412))"));

    [Theory]
    [InlineData("(book \"Dune\" \"412\")", "book: pages must be Integer, but was given \"412\", a String")]
    [InlineData("(defrecord p [(x :type Strin)])", "unknown type Strin")]
    public void TypedFieldsAreChecked(string source, string message) => Assert.Equal(message, Fails(source));

    [Theory]
    [InlineData("(defrecord node [(next :type (or node nil))]) (node (node nil))", "#<node :next #<node :next nil>>")]
    [InlineData("""
        (defunion tree (leaf) (branch (left :type tree) (right :type tree)))
        (tree? (branch (leaf) (leaf)))
        """, "true")]
    public void ATypeCanNameItself(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(defunion expr (num n) (add (l :type num))) (.ToString (add (num 1)))", "\"add { L = num { N = 1 } }\"")]
    [InlineData("(defunion box (box value)) (defrecord holder [(b :type box)]) (:b (holder (box 1)))", "#<box :value 1>")]
    [InlineData("(defrecord p [x] (:members (method ToString [this] String \"mine\"))) [(.ToString (p 1)) (str (p 1))]", "[\"mine\" \"mine\"]")]
    [InlineData("(defn-async f [] (book \"a\" 99999999999999999999)) (:pages (await (f)))", "99999999999999999999N")]
    [InlineData("(let [{:keys [title] :or {title nil}} (book \"a\" 1)] title)", "\"a\"")]
    [InlineData("(let [{:keys [author] :or {author nil}} (book \"a\" 1)] author)", "nil")]
    [InlineData("(.Title (book \"Dune\" 412))", "\"Dune\"")]
    [InlineData("(let [b (book \"Dune\" 412)] (.Pages b))", "412")]
    [InlineData("(.ToString (book \"Dune\" 412))", "\"book { Title = Dune, Pages = 412 }\"")]
    [InlineData("(.Equals (book \"a\" 1) (book \"a\" 1))", "true")]
    [InlineData("(.Equals (book '(1) 1) (book '(1) 1))", "true")]
    [InlineData("(System.Text.Json.JsonSerializer:Serialize (cast object (book \"Dune\" 412)))", "\"{\\\"Title\\\":\\\"Dune\\\",\\\"Pages\\\":412}\"")]
    [InlineData("(def all (new System.Collections.Generic.List<object>)) (.Add all (book \"a\" 1)) (.Contains all (book \"a\" 1))", "true")]
    [InlineData("(def all (new System.Collections.Generic.List<object>)) (.Add all (book \"a\" 1)) (.Item all 0)", "#<book :title \"a\" :pages 1>")]
    [InlineData("(.IsValueType (.GetType (book \"a\" 1)))", "false")]
    [InlineData("(defrecord point :struct [(x :type Decimal) y]) (.IsValueType (.GetType (point 1M 2)))", "true")]
    [InlineData("(defrecord point :struct [(x :type Decimal) y]) (:x (point 1M 2))", "1M")]
    [InlineData("(defrecord user [read-write]) (.ReadWrite (user 1))", "1")]
    [InlineData("(defrecord n [(next :type (or n nil))]) (.Next (n (n nil)))", "#<n :next nil>")]
    [InlineData("(defunion shape (circle r) (dot)) (.StartsWith (.Name (.BaseType (.GetType (circle 1)))) \"shape\")", "true")]
    [InlineData("(defunion tree (leaf) (branch (left :type tree) (right :type tree))) (.Right (branch (leaf) (leaf)))", "#<leaf>")]
    [InlineData("(defclass Shelf (field Held book)) (def s (new Shelf)) (set! (.Held s) (book \"a\" 1)) (:title (.Held s))", "\"a\"")]
    [InlineData("""
        (defrecord square [(side :type Integer)] (:members (method Area [this] Int32 (* (:side this) (.Side this)))))
        (.Area (square 3))
        """, "9")]
    public void ARecordIsADotNetClass(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(defrecord p [x] (:members (method GetHashCode [this] Int32 1)))", "defrecord: p already has a GetHashCode")]
    [InlineData("(defrecord p [x] (:members (property X Int32 (get [this] 1))))", "defrecord: p already has a X")]
    [InlineData("(let [{:strs [title]} (book \"a\" 1)] title)", "a record's fields are read by keyword, not \"title\"")]
    public void WhatARecordCannotDoIsRefused(string source, string message) => Assert.Equal(message, Fails(source));

    [Fact]
    public void FieldsThatShareADotNetNameAreRefused() => Assert.Equal(
        "defrecord: the fields read-write and readWrite are both ReadWrite in .NET",
        Fails("(defrecord p [read-write readWrite])"));

    [Theory]
    [InlineData("(with (book \"Dune\" 412) :pages 500)", "#<book :title \"Dune\" :pages 500>")]
    [InlineData("(def b (book \"a\" 1)) (with b :title \"b\" :pages 2) b", "#<book :title \"a\" :pages 1>")]
    public void WithMakesAChangedCopy(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(with (book \"a\" 1) :titel \"b\")", "with: book has no field :titel")]
    [InlineData("(with (book \"a\" 1) :pages \"b\")", "book: pages must be Integer, but was given \"b\", a String")]
    [InlineData("(with 5 :pages 1)", "with: expected a record, got 5")]
    [InlineData("(with (book \"a\" 1) :pages)", "with expects (with record :field value ...)")]
    public void WithIsChecked(string source, string message) => Assert.Equal(message, Fails(source));

    [Fact]
    public void AnEvaluatorWithRecordClassesUnloads()
    {
        var made = MakeAndDispose();
        for (var i = 0; i < 20 && made.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(made.IsAlive);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference MakeAndDispose()
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(
            "(defunion shape (circle r) (dot)) (defrecord b [(s :type shape)]) (.GetType (b (circle 1)))"))
            result = evaluator.Eval(expression);
        return new WeakReference(((DotNetObject)result).Value);
    }
}
