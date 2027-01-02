namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class CheckModuleNameTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private const string Geo = """
        (module geo (export Point Point? Id Box Named label origin area Shape Shape? dot dot? sq sq?))
        (defrecord Point [x])
        (deftype Id Integer)
        (defunion Box<T> (box (v :type T)))
        (defprotocol Named (label [t]))
        (def origin 0)
        (defn area [(r :type Integer)] :returns Integer (* r r))
        (defunion Shape (dot) (sq s))
        """;

    private (int Code, string Output, string Problems) Check(string source, string file = "app.lsp")
    {
        _folder.Write("app.lsp", source);
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Lispish.Check.Run(Path.Combine(_folder.Path, file), output, errors);
        return (code, _folder.Said(output), _folder.Said(errors));
    }

    [Theory]
    [InlineData("(println geo/origin)", "geo/origin")]
    [InlineData("(println (geo/area 2))", "geo/area")]
    [InlineData("(println (geo/Point 1))", "geo/Point")]
    [InlineData("(println (geo/sq 1))", "geo/sq")]
    [InlineData("(println (geo/label 1))", "geo/label")]
    public void A_value_written_with_the_modules_name_is_not_defined(string code, string name)
    {
        _folder.Write("geo.lsp", Geo);
        var (exit, _, problems) = Check($"(require geo)\n{code}\n");
        Assert.Equal(1, exit);
        Assert.Contains($"'{name}' is not defined", problems);
        Assert.Contains("(require geo :as geo)", problems);
    }

    [Fact]
    public void The_alias_that_the_file_has_is_what_to_write()
    {
        _folder.Write("geo.lsp", Geo);
        var (_, _, problems) = Check("(require geo :as g)\n(println geo/origin g/origin)\n");
        Assert.Contains("'geo/origin' is not defined", problems);
        Assert.Contains("Write g/origin.", problems);
    }

    [Fact]
    public void Types_and_their_tests_take_the_modules_name()
    {
        _folder.Write("geo.lsp", Geo);
        var (exit, _, problems) = Check("""
            (require geo)
            (defn f [(p :type geo/Point) (s :type geo/Shape)] :returns Any
              (match s (geo/dot) p (geo/sq n) n))
            (defrecord R [x])
            (extend R geo/Named (label [t] 1))
            (println f geo/Point? (geo/Shape? 1) (expect geo/Id 1) (matches? geo/Point 1) (satisfies? geo/Named 1))
            (println (expect (geo/Box Integer) (expect Any nil)))
            """);
        Assert.DoesNotContain("is not defined", problems);
        Assert.DoesNotContain("does not export", problems);
    }

    [Fact]
    public void A_file_that_is_checked_brings_what_it_requires_with_it()
    {
        _folder.Write("lib/deep.lsp", "(module deep (export one))\n(defn one [] :returns Integer (+ 1 \"x\"))\n");
        _folder.Write("geo.lsp", "(module geo (export two))\n(require \"lib/deep.lsp\" :as d)\n(defn two [] :returns Integer (d/one))\n");
        var (exit, output, problems) = Check("(require geo :as g)\n(println (g/two))\n");
        Assert.Equal(1, exit);
        Assert.StartsWith("Checked 3 files: 1 error.", output);
        Assert.Contains("deep.lsp:2", problems);
    }

    [Fact]
    public void A_wrong_value_passed_to_a_required_module_is_reported_once()
    {
        _folder.Write("geo.lsp", Geo);
        var (_, output, problems) = Check("(require geo :as g)\n(println (g/area \"2\"))\n");
        Assert.StartsWith("Checked 2 files: 1 error.", output);
        Assert.Contains("app.lsp:2", problems);
    }

    [Theory]
    [InlineData("(+ 1 (stm/semaphore 1))", 1)]
    [InlineData("(stm/acquire! (stm/semaphore 1))", 0)]
    public void What_a_shipped_module_says_it_returns_is_known(string code, int exit)
    {
        var (found, _, problems) = Check($"(require lispish.stm :as stm)\n{code}\n");
        Assert.True(exit == found, problems);
        if (exit == 1) Assert.Contains("counting-semaphore", problems);
    }

    private const string Untested = """
        (module shapes (export Shape? sq circle circle?))
        (defunion Shape (sq s) (circle r))
        """;

    [Fact]
    public void A_case_whose_test_is_not_referred_says_why_it_is_not_a_case()
    {
        _folder.Write("shapes.lsp", Untested);
        const string code = """
            (require shapes :refer (Shape? sq circle circle?))
            (defn f [v] :returns Any (match v (circle r) r (sq s) s))
            (println (f (sq 2)))
            """;
        var (_, _, problems) = Check(code);
        Assert.Contains("sq is not a case of Shape here", problems);
        Assert.Contains("sq?", problems);

        var (exit, _, errors) = _folder.Run("app.lsp");
        Assert.Equal(1, exit);
        Assert.Contains("sq is not a case of Shape here", errors);
        Assert.Contains("Export sq?", errors);
    }

    [Theory]
    [InlineData(":refer (sq)", "(match v (sq s) s :else 0)")]
    [InlineData(":as g", "(match v (g/sq s) s :else 0)")]
    public void A_case_whose_test_is_missing_is_warned_of(string how, string match)
    {
        _folder.Write("shapes.lsp", Untested);
        var (exit, _, problems) = Check($"(require shapes {how})\n(defn f [v] :returns Any {match})\n(println f)\n");
        Assert.Equal(1, exit);
        Assert.Contains("sq s", problems);
        Assert.Contains("binds the whole value", problems);
    }

    [Fact]
    public void A_case_with_other_than_one_field_says_why_it_is_not_read_as_one()
    {
        _folder.Write("shapes.lsp", "(module shapes (export rect))\n(defunion Shape (rect w h) (dot))\n");
        var (exit, _, problems) = Check("(require shapes :refer (rect))\n(defn f [v] :returns Any (match v (rect w h) w :else 0))\n(println f)\n");
        Assert.Equal(1, exit);
        Assert.Contains("rect is not read as a case, as rect? is not in scope", problems);
    }

    [Fact]
    public void A_type_pattern_with_properties_on_such_a_case_is_only_warned_of()
    {
        _folder.Write("shapes.lsp", Untested);
        var (_, output, problems) = Check("(require shapes :refer (sq))\n(defn f [v] :returns Any (match v (sq s :s n) n :else 0))\n(println f)\n");
        Assert.Contains("(sq s :s n) binds the whole value to s", problems);
        Assert.Contains("1 warning", output);
        Assert.DoesNotContain("error", output);
    }

    [Fact]
    public void What_else_is_wrong_is_not_blamed_on_the_test()
    {
        _folder.Write("shapes.lsp", Untested);
        var (_, _, problems) = Check("(require shapes :refer (sq))\n(defn f [v] :returns Any (match v (sq s) s (String a) a (String b) b))\n(println f)\n");
        Assert.Contains("String is matched twice", problems);
        Assert.DoesNotContain("not in scope", problems);
    }

    [Fact]
    public void A_renamed_case_is_told_to_rename_its_test()
    {
        _folder.Write("shapes.lsp", "(module shapes (export sq sq?))\n(defunion Shape (sq s) (circle r))\n");
        var (_, _, problems) = Check("(require shapes :refer (sq sq?) :rename ((sq square)))\n(defn f [v] :returns Any (match v (square s) s :else 0))\n(println f)\n");
        Assert.Contains("(sq? square?)", problems);
    }

    [Theory]
    [InlineData("(expect g/Pint 1)")]
    [InlineData("(matches? (List g/Pint) 1)")]
    public void A_type_that_a_module_does_not_export_is_still_reported(string code)
    {
        _folder.Write("geo.lsp", Geo);
        var (_, _, problems) = Check($"(require geo :as g)\n(println {code})\n");
        Assert.Contains("geo does not export Pint", problems);
    }

    [Fact]
    public void A_space_before_a_constructor_does_not_hide_it()
    {
        _folder.Write("geo.lsp", Geo);
        var (_, _, problems) = Check("(require geo)\n(println ( geo/Point 1))\n");
        Assert.Contains("'geo/Point' is not defined", problems);
    }

    [Fact]
    public void A_case_with_its_test_is_not_warned_of()
    {
        _folder.Write("shapes.lsp", "(module shapes (export sq sq?))\n(defunion Shape (sq s) (circle r))\n");
        var (_, _, problems) = Check("(require shapes :refer (sq sq?))\n(defn f [v] :returns Any (match v (sq s) s :else 0))\n(println f)\n");
        Assert.DoesNotContain("binds the whole value", problems);
    }

    [Theory]
    [InlineData("(String long)")]
    [InlineData("(object Int32)")]
    [InlineData("(string int)")]
    public void The_types_of_a_mutable_dictionary_are_not_names(string types)
    {
        var (_, _, problems) = Check($"(println (mutable-dict {types}))\n");
        Assert.DoesNotContain("is not defined", problems);
    }

    [Fact]
    public void The_first_entry_of_a_mutable_dictionary_is_still_code()
    {
        var (_, _, problems) = Check("(println (mutable-dict (long nope)))\n");
        Assert.Contains("'nope' is not defined", problems);
    }
}
