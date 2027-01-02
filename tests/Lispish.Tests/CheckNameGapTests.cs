namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class CheckNameGapTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private const string Geo = """
        (module geo (export area Box Pair Shape dot sq Color Failed IShown Id))
        (defn area [(r :type Integer)] :returns Integer (* r r))
        (defrecord Box [v])
        (defrecord Pair [a b])
        (defunion Shape (dot) (sq s))
        (defenum Color :Red :Green)
        (defexception Failed [])
        (definterface IShown)
        (deftype Id Integer)
        """;

    private string Check(string source)
    {
        _folder.Write("geo.lsp", Geo);
        _folder.Write("app.lsp", source);
        var (output, errors) = (new StringWriter(), new StringWriter());
        Lispish.Check.Run(Path.Combine(_folder.Path, "app.lsp"), output, errors);
        return _folder.Said(errors);
    }

    [Theory]
    [InlineData("(println (area 2))")]
    [InlineData("(println area)")]
    public void A_plain_require_of_a_module_brings_in_no_bare_name(string code)
    {
        var problems = Check($"(require geo)\n{code}\n");

        Assert.Contains("'area' is not defined", problems);
        Assert.Contains("(require geo :refer (area))", problems);
    }

    [Fact]
    public void A_plain_require_of_a_file_brings_in_what_it_and_what_it_requires_define()
    {
        _folder.Write("inner.lsp", "(defn one [] :returns Integer 1)\n");
        _folder.Write("outer.lsp", "(require \"inner.lsp\")\n(defn two [] :returns Integer 2)\n");

        Assert.Empty(Check("(require \"outer.lsp\")\n(println (+ (one) (two)))\n"));
    }

    [Theory]
    [InlineData("(Box v) v", "(Box v) binds the whole value to v, as Box? is not in scope")]
    [InlineData("(Pair a b) a", "Pair is not read as a record, as Pair? is not in scope")]
    public void A_record_matched_without_its_test_is_reported(string clause, string said)
    {
        var problems = Check($"(require geo :refer (Box Pair))\n(defn f [x] :returns Any (match x {clause} _ 0))\n(println f)\n");

        Assert.Contains(said, problems);
        Assert.Contains("Record read as a type", problems);
    }

    [Theory]
    [InlineData("(println geo/Box)", "'geo/Box' is not defined")]
    [InlineData("(println geo/Shape)", "'geo/Shape' is a type, and has no value")]
    [InlineData("(println geo/Color)", "'geo/Color' is a type, and has no value")]
    [InlineData("(println geo/Failed)", "'geo/Failed' is a type, and has no value")]
    [InlineData("(def x geo/IShown) (println x)", "'geo/IShown' is a type, and has no value")]
    public void A_type_of_a_module_used_as_a_value_is_reported(string code, string said) =>
        Assert.Contains(said, Check($"(require geo)\n{code}\n"));

    [Theory]
    [InlineData("(defunion S (s1)) (println S)")]
    [InlineData("(defenum S :A) (println (list S))")]
    [InlineData("(definterface S) (def x S) (println x)")]
    [InlineData("(require geo :refer (Shape)) (println Shape)")]
    public void A_type_used_as_a_value_by_its_own_name_is_reported(string code)
    {
        var problems = Check(code + "\n");

        Assert.Contains("is a type, and has no value", problems);
    }

    [Theory]
    [InlineData("(println geo/Id (matches? geo/Box 1) (new geo/Failed))")]
    [InlineData("(println (try 1 (catch geo/Failed e 2)) geo/Color.Red)")]
    public void A_type_where_a_type_is_written_is_not_reported(string code) =>
        Assert.DoesNotContain("has no value", Check($"(require geo)\n{code}\n"));

    [Fact]
    public void A_local_exception_can_be_made_and_caught() =>
        Assert.Empty(Check("(defexception Bad [])\n(println (try (throw (new Bad)) (catch Bad e 2)))\n"));

    [Theory]
    [InlineData("(import [System.Array :as Arrays])")]
    [InlineData("(import System.Array :named Arrays)")]
    [InlineData("(import System.Array :as Arrays.Of)")]
    public void An_import_that_would_not_run_is_reported(string code) =>
        Assert.Contains("import", Check(code + "\n"));

    [Theory]
    [InlineData("(import System.Text.StringBuilder :as SB)", "SB")]
    [InlineData("(import System.Text.StringBuilder)", "StringBuilder")]
    [InlineData("(import (System.Text StringBuilder))", "StringBuilder")]
    [InlineData("(defrecord Held [v])", "Held")]
    public void A_dictionary_of_a_type_that_the_file_names_has_types(string declared, string name) =>
        Assert.DoesNotContain("'long' is not defined", Check($"{declared}\n(println (mutable-dict (long {name})))\n"));

    [Theory]
    [InlineData("(require pr)", "pr/Named")]
    [InlineData("(require pr :as p)", "p/Named")]
    public void A_method_of_extend_need_not_be_in_scope(string require, string protocol)
    {
        _folder.Write("pr.lsp", "(module pr (export Named label))\n(defprotocol Named (label [t] :returns Any))\n");

        Assert.DoesNotContain("is not defined",
            Check($"{require}\n(defrecord R [x])\n(extend R {protocol} (label [t] 1))\n"));
    }
}
