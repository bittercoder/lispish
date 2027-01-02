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
}
