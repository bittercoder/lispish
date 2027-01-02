using Lispish.LanguageServer;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class CheckNotDotNetTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private const string Geo = """
        (module geo (export Box Shape dot sq Id))
        (defrecord Box [v])
        (defunion Shape (dot) (sq s))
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
    [InlineData("(require geo)\n(typeof geo/Box)")]
    [InlineData("(require geo)\n(typeof geo/Shape)")]
    [InlineData("(require geo)\n(typeof geo/Id)")]
    [InlineData("(require geo)\n(as geo/Box 1)")]
    [InlineData("(require geo)\n(cast geo/Box 1)")]
    [InlineData("(require geo :as g)\n(cast g/Box 1)")]
    [InlineData("(require geo :refer (Box))\n(typeof Box)")]
    [InlineData("(defrecord R [v])\n(as R 1)")]
    // Nothing calls f, and every call of it would fail.
    [InlineData("(defrecord R [v])\n(defn f [x] (as R x))")]
    public void A_type_of_the_programs_is_not_a_dotnet_type(string source) =>
        Assert.Contains("Not a .NET type", Check(source));

    [Theory]
    [InlineData("(typeof System.Int64)")]
    [InlineData("(cast long 1)")]
    [InlineData("(defunion-types Value long System.String)\n(typeof Value)")]
    [InlineData("(defenum Color :Red)\n(typeof Color)")]
    [InlineData("(defunion Either long System.String)\n(typeof Either)")]
    [InlineData("(require geo)\n(matches? geo/Box 1)")]
    public void A_dotnet_type_is_not_reported(string source) => Assert.DoesNotContain("Not a .NET type", Check(source));

    [Theory]
    [InlineData("(require geo :refer (Shape Box))\n(mutable-dict (long Shape))")]
    [InlineData("(require geo :refer (Shape))\n(mutable-dict (Shape long))")]
    [InlineData("(require geo)\n(mutable-dict (long geo/Shape))")]
    [InlineData("(defunion-types Value long System.String)\n(mutable-dict (long Value))")]
    [InlineData("(defunion-types Value long System.String)\n(mutable-dict (Value object))")]
    [InlineData("(deftype Id Integer)\n(mutable-dict (long Id))")]
    public void Long_is_a_type_beside_a_type_from_elsewhere(string source)
    {
        var said = Check(source);
        Assert.DoesNotContain("'long'", said);
        Assert.DoesNotContain("'object'", said);
    }

    [Fact]
    public void A_misspelt_type_beside_long_is_still_reported() =>
        Assert.Contains("'shpe' is not defined", Check("(mutable-dict (long shpe))"));

    [Theory]
    [InlineData("(require geo :refer (Box))\n(println (dot))", "(require geo :refer (Box dot))")]
    [InlineData("(require \"geo.lsp\" :refer (Box dot))\n(println (sq 1))", "(require \"geo.lsp\" :refer (Box dot sq))")]
    public void A_second_bare_name_is_added_to_the_refer_list(string source, string advised) =>
        Assert.Contains(advised, Check(source));

    [Fact]
    public void A_vector_after_refer_is_reported_once()
    {
        var said = Check("(require geo :refer [Box])\n(println (Box 1))");
        Assert.Contains("write these in parentheses", said);
        Assert.DoesNotContain("is not defined", said);
    }

    [Theory]
    [InlineData("(def sb (new System.Text.StringBuilder))\n(doto sb (.Apend \"x\"))", "no public instance member named Apend")]
    [InlineData("(doto (new System.Text.StringBuilder) (.Nope))", "no public instance member named Nope")]
    [InlineData("(doto (new System.Text.StringBuilder) (.ToString 1 2 3))", "does not take 3 arguments")]
    [InlineData("(def ints (new System.Collections.Generic.List<int>))\n(doto ints (.Add \"a\"))", "this is a String")]
    public void A_member_call_written_as_a_doto_step_is_judged(string source, string expected) =>
        Assert.Contains(expected, Check(source));

    [Fact]
    public void A_right_doto_step_is_not_reported() => Assert.DoesNotContain("warning",
        Check("(def sb (new System.Text.StringBuilder))\n(doto sb (.Append \"x\") .ToString (.Append 1))"));

    [Fact]
    public void A_loaded_file_knows_the_types_of_what_its_loader_defines()
    {
        _folder.Write("part.lsp", """
            (defn a [(n :type Integer)] (twice n))
            (defn b [] (origin))
            (defn e [(p :type Pt)] (:x p))
            (defn f [] (near 1))
            """);
        var said = Check("""
            (require geo :refer (Box))
            (defrecord Pt [(x :type Integer)])
            (defn origin [] (Pt 0))
            (defn twice [(n :type Integer)] :returns Integer (* 2 n))
            (defn near [(n :type Integer)] n)
            (load "part.lsp")
            """);
        Assert.Equal("", said);
    }

    [Fact]
    public void A_loaded_file_is_told_of_a_wrong_value_for_what_its_loader_defines()
    {
        _folder.Write("part.lsp", "(twice \"s\")\n(Pt \"t\")\n");
        var said = Check("""
            (defrecord Pt [(x :type Integer)])
            (defn twice [(n :type Integer)] :returns Integer (* 2 n))
            (load "part.lsp")
            """);
        Assert.Contains("\"s\"", said);
        Assert.Contains("\"t\"", said);
    }

    [Fact]
    public void A_distinct_type_is_not_called_a_record() =>
        Assert.Contains("a type that deftype makes", Check("(deftype UserId Integer :distinct)\n(typeof UserId)"));

    [Theory]
    [InlineData("(require geo :refer (Box) :rename [[Box Crate]])\n(println (Crate 1))")]
    [InlineData("(require geo :refer (Box) :rename ([Box Crate]))\n(println (Crate 1))")]
    public void A_vector_after_rename_is_reported_once_with_its_whole_correction(string source)
    {
        var said = Check(source);
        Assert.Contains("Write :rename ((Box Crate)).", said);
        Assert.DoesNotContain("is not defined", said);
    }

    [Fact]
    public void A_renamed_name_by_its_old_spelling_is_not_added_again() => Assert.DoesNotContain("(Box Box)",
        Check("(require geo :refer (Box) :rename ((Box Crate)))\n(println (Box 1))"));

    [Fact]
    public void A_loaded_files_record_may_hold_one_of_its_loaders()
    {
        _folder.Write("part.lsp", "(defrecord Line [(a :type Pt)])\n(defn f [(l :type Line)] :returns String (:x (:a l)))\n");
        var said = Check("(defrecord Pt [(x :type Integer)])\n(load \"part.lsp\")\n");
        Assert.Contains("Integer", said);
    }

    [Fact]
    public void A_type_that_two_loaders_declare_differently_is_not_judged()
    {
        _folder.Write("part.lsp", "(defn f [(p :type Pt)] :returns String (:x p))\n");
        _folder.Write("one.lsp", "(defrecord Pt [(x :type Integer)])\n(load \"part.lsp\")\n");
        _folder.Write("two.lsp", "(defrecord Pt [(x :type String)])\n(load \"part.lsp\")\n");
        var (output, errors) = (new StringWriter(), new StringWriter());
        Lispish.Check.Run(_folder.Path, output, errors);
        Assert.DoesNotContain("this is Integer", _folder.Said(errors));
    }
}
