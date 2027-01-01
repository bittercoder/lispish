using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check says of a generic union of a required file whose name starts with a lowercase letter.</summary>
public sealed class RequiredGenericUnionTests
{
    private static List<Finding> Found(string source)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(folder, "boxes.lsp"), "(defunion box<A> (full (v :type A)) (none))\n");
        var main = Path.Combine(folder, "main.lsp");
        File.WriteAllText(main, source);
        var checker = new Checker(() => new Evaluator());
        checker.Folder(folder);
        return [.. checker.Check(main).Findings.Where(f => f.Severity <= 2)];
    }

    [Fact]
    public void Its_name_takes_types() =>
        Assert.DoesNotContain(Found("(require \"boxes.lsp\")\n(defn f [(b :type (box Integer))] b)\n(f (full 1))"), _ => true);

    [Fact]
    public void A_wrong_value_is_reported() =>
        Assert.Equal("wrong-type",
            Assert.Single(Found("(require \"boxes.lsp\")\n(defn f [(b :type (box Integer))] b)\n(f 5)")).Code);
}
