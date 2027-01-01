namespace Lispish.LanguageServer.Tests;

/// <summary>
/// Nothing is said of what is written for a name that may be a macro or a form that cannot be read, by any of the passes.
/// </summary>
[LooseByDefault]
public class UnjudgedTests
{
    private const string Inside = "(defn g [a] a)\n(m (g 1 2 3) (new System.Nope) (if) (System.Math:Cube 2))";

    private static IEnumerable<string> Codes(Server server, string text) =>
        server.CheckText("file:///main.lsp", text).Where(f => f.Severity <= 2 && f.Code != "module").Select(f => f.Code!);

    [Theory]
    [InlineData("(require \"missing.lsp\" :refer (m))\n")]
    [InlineData("(require \"missing.lsp\")\n")]
    public void OfWhatAFileThatCannotBeReadGives(string require) =>
        Assert.Empty(Codes(Server.ForCheck(() => new Evaluator()), require + Inside));

    [Fact]
    public void OfWhatAnExtensionLists()
    {
        var library = new PackageLibrary("Acme", "1.0.0", [], new Dictionary<string, string>(),
            [new PackageExtension("Acme.Extension", ["m"])], null);
        var libraries = new ProjectLibraries(PackageScope.Empty.With([library], ["Acme"]), false, false);

        Assert.Empty(Codes(Server.ForCheck(() => new Evaluator(), libraries), Inside));
    }

    [Fact]
    public void TheSameIsReportedOfACall() =>
        Assert.Equal(["bad-form", "unknown-member", "unknown-type", "wrong-arity"],
            Codes(Server.ForCheck(() => new Evaluator()), "(defn m [a b c d] a)\n" + Inside).Order());
}
