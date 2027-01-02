namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class ModuleQualifiedTypeTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private const string Geo = """
        (module acme.geo (export Point Point? Id Area Shape Shape? dot dot? sq sq? Box Named Color Tag? origin))
        (defrecord Point [x])
        (deftype Id Integer)
        (deftype Area :distinct Integer)
        (defunion Shape (dot) (sq s))
        (defclass Box (property V int))
        (defprotocol Named (label [t]))
        (defenum Color :red :green)
        (defunion Tag (tag))
        (def origin (Point 0))
        """;

    private (int Code, string Log, string Errors) Run(string source)
    {
        _folder.Write("acme/geo.lsp", Geo);
        _folder.Write("main.lsp", "(defn say [x] (.Append log (str x)))\n" + source);
        return _folder.Run("main.lsp");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" :as g")]
    [InlineData(" :refer (origin)")]
    public void A_type_is_written_with_the_modules_name_however_it_is_required(string how)
    {
        var (code, _, errors) = Run($"""
            (require acme.geo{how})
            (defn a [(x :type acme.geo/Id)] :returns Any x)
            (defn b [(x :type acme.geo/Point)] :returns Any x)
            (defn c [(x :type acme.geo/Box)] :returns Any x)
            (defn d [(x :type acme.geo/Named)] :returns Any x)
            (defn e [(x :type acme.geo/Color)] :returns Any x)
            (defn f [(x :type acme.geo/Area)] :returns Any x)
            (defn g [(x :type acme.geo/Shape)] :returns Any x)
            (defn h [(x :type (List acme.geo/Point))] :returns Any x)
            """);
        Assert.Equal((0, ""), (code, errors));
    }

    [Theory]
    [InlineData("acme.geo/Id", "\"s\"")]
    [InlineData("acme.geo/Point", "1")]
    [InlineData("acme.geo/Shape", "1")]
    [InlineData("acme.geo/Area", "1")]
    public void A_wrong_value_is_refused(string type, string value)
    {
        var (code, _, errors) = Run($"""
            (require acme.geo)
            (defn f [(x :type {type})] :returns Any x)
            (f {value})
            """);
        Assert.Equal(1, code);
        Assert.Contains("Wrong type", errors);
    }

    [Fact]
    public void Patterns_take_the_modules_name()
    {
        var (code, log, errors) = Run("""
            (require acme.geo :as g)
            (say (match (g/Point 1) (acme.geo/Point x) x _ 0))
            (say (match 2 (acme.geo/Id i) i _ 0))
            (say (match (g/sq 3) (acme.geo/dot) 0 (acme.geo/sq s) s))
            """);
        Assert.Equal((0, "123", ""), (code, log, errors));
    }

    [Fact]
    public void Type_definitions_take_the_modules_name()
    {
        var (code, log, errors) = Run("""
            (require acme.geo :as g)
            (defunion U (u (p :type acme.geo/Point)))
            (deftype V (or acme.geo/Id nil))
            (defrecord R [(s :type acme.geo/Shape)])
            (defn f [(x :type V)] :returns Any x)
            (u g/origin) (f 1) (R (g/dot))
            (f "no")
            """);
        Assert.Equal(1, code);
        Assert.Contains("this is a String", errors);
    }

    [Theory]
    [InlineData("acme.geo/origin")]
    [InlineData("(acme.geo/Point 1)")]
    [InlineData("(acme.geo/dot)")]
    public void Values_are_not_given_by_the_modules_name(string written)
    {
        var (code, _, errors) = Run($"(require acme.geo)\n{written}");
        Assert.Equal(1, code);
        Assert.Contains("nothing is named acme.geo/", errors);
    }

    [Fact]
    public void An_alias_spelt_as_a_modules_name_wins()
    {
        _folder.Write("other.lsp", "(module other (export Id))\n(deftype Id String)");
        var (code, _, errors) = Run("""
            (require acme.geo)
            (require "other.lsp" :as acme.geo)
            (defn f [(x :type acme.geo/Id)] :returns Any x)
            (f "s")
            """);
        Assert.Equal((0, ""), (code, errors));
    }

    [Fact]
    public void A_type_that_is_not_exported_is_unknown()
    {
        _folder.Write("acme/hid.lsp", "(module acme.hid (export a))\n(deftype Hidden Integer)\n(def a 1)");
        var (code, _, errors) = Run("(require acme.hid)\n(defn f [(x :type acme.hid/Hidden)] x)");
        Assert.Equal(1, code);
        Assert.Contains("no type has this name", errors);
    }

    [Theory]
    [InlineData("Shape", "union Shape")]
    [InlineData("Point", "A record with the fields x.")]
    [InlineData("Id", "type Id")]
    public void Doc_describes_a_type_written_with_the_modules_name(string type, string said)
    {
        var (code, log, errors) = Run($"(require acme.geo)\n(say (doc-string 'acme.geo/{type}))");
        Assert.Equal((0, ""), (code, errors));
        Assert.Contains(said, log);
    }

    [Fact]
    public void Meta_is_read_by_the_modules_name()
    {
        _folder.Write("acme/tagged.lsp", "(module acme.tagged (export Item))\n(defmeta table [(name :type String)] :on #{:record})\n"
            + "(defrecord Item (:meta (table \"items\")) [x])");
        var (code, log, errors) = Run("(require acme.tagged)\n(say (meta acme.tagged/Item))");
        Assert.Equal((0, ""), (code, errors));
        Assert.Contains("items", log);
    }
}
