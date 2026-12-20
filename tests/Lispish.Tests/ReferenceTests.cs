using Lispish;

namespace Lispish.Tests;

/// <summary>What the reference of the language's names is made from: for each, its kind, signature, doc and where it is from.</summary>
public class ReferenceTests
{
    private static IReadOnlyList<ReferenceEntry> Referenced()
    {
        using var evaluator = new Evaluator();
        return evaluator.Reference();
    }

    private static readonly IReadOnlyList<ReferenceEntry> All = Referenced();

    private static ReferenceEntry Entry(string name) => All.Single(e => e.Name == name && e.Kind != "record-type");

    [Fact]
    public void AMacroOfTheCoreLibraryKnowsTheFileItIsIn()
    {
        var when = Entry("when");
        Assert.Equal("macro", when.Kind);
        Assert.Equal("control", when.Area);
        Assert.Equal("(when test & body)", when.Signature);
        Assert.StartsWith("Evaluates the body if test is true", when.Doc);
    }

    [Fact]
    public void AFunctionOfTheCoreLibraryHasItsDefinition()
    {
        var sort = Entry("sort");
        Assert.Equal("ordering", sort.Area);
        Assert.StartsWith("(define (sort", sort.Definition);
    }

    [Fact]
    public void ADefinitionHasItsDocStringOverSeveralLines()
    {
        var lines = Entry("$").Definition!.Split('\n');
        Assert.StartsWith("(defmacro $ (& parts)", lines[0]);
        Assert.StartsWith("  \"Formats a string template", lines[1]);
        var doc = lines.Skip(1).TakeWhile(l => !l.EndsWith("\"")).Append(lines.First(l => l.EndsWith("\"") && l.StartsWith("   "))).ToList();
        Assert.True(doc.Count > 1, "the doc string is on one line");
        Assert.All(doc, l => Assert.True(l.Length <= 88, l));
        Assert.Contains("Bindings and :culture", string.Join(" ", doc.Select(l => l.Trim())));
    }

    [Fact]
    public void ANameDefinedInCSharpHasNoFileAndNoDefinition()
    {
        var filter = Entry("filter");
        Assert.Equal("function", filter.Kind);
        Assert.Null(filter.Area);
        Assert.Null(filter.Definition);
        Assert.False(string.IsNullOrEmpty(filter.Doc));
    }

    [Fact]
    public void ASpecialFormHasItsSignatureAndDoc()
    {
        var @if = Entry("if");
        Assert.Equal("special-form", @if.Kind);
        Assert.Equal("(if test then [else])", @if.Signature);
        Assert.False(string.IsNullOrEmpty(@if.Doc));
    }

    [Fact]
    public void AMacroShowsWhatACallOfItExpandsTo()
    {
        Assert.Equal("(if test nil (do body-1 body-2))", Entry("unless").Expansion);
        Assert.Null(Entry("if").Expansion);
    }

    [Fact]
    public void HelpersAreNotInIt() => Assert.DoesNotContain(All, e => e.Name.StartsWith('%'));

    // These read the sources, not the evaluator, so that a name the reference misses cannot also be missing here.
    [Fact]
    public void EverythingTheCoreLibraryDefinesIsInItWithItsFile()
    {
        var missing = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(Root, "src/Lispish/lib/core"), "*.lsp"))
        {
            var area = Path.GetFileNameWithoutExtension(file);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                File.ReadAllText(file), @"^\((?:defmacro|define-async|define|defgeneric|defexception|defprotocol|defrecord) \(?([^\s()]+)",
                System.Text.RegularExpressions.RegexOptions.Multiline))
            {
                var name = m.Groups[1].Value;
                if (name.StartsWith('%')) continue;
                if (!All.Any(e => e.Name == name && e.Area == area)) missing.Add($"{name} ({area})");
            }
        }

        Assert.True(missing.Count == 0, "Not in the reference with their file: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryFormThatIsCalledHasADocAndASignature()
    {
        var lacking = All
            .Where(e => e.Kind is "function" or "macro" or "special-form" or "generic" or "protocol")
            .Where(e => string.IsNullOrWhiteSpace(e.Doc)
                || e.Kind is "function" or "macro" or "special-form" && string.IsNullOrWhiteSpace(e.Signature))
            .Select(e => $"{e.Name} ({e.Kind})");
        Assert.Empty(lacking);
    }

    [Fact]
    public void ASignatureIsACallOfTheName() =>
        Assert.Empty(All.Where(e => e.Signature is not null && !e.Signature.StartsWith($"({e.Name}") && !e.Signature.StartsWith("(import"))
            .Select(e => $"{e.Name}: {e.Signature}"));

    [Fact]
    public void EverySpecialFormTheEvaluatorHandlesIsListed()
    {
        var source = File.ReadAllText(Path.Combine(Root, "src/Lispish/Evaluator.cs"));
        var start = source.IndexOf("switch (special.Name)", StringComparison.Ordinal);
        Assert.True(start > 0, "the dispatch of special forms moved: update this test");
        var end = source.IndexOf("\n                    }\n", start, StringComparison.Ordinal);
        Assert.True(end > start, "the dispatch of special forms moved: update this test");
        var handled = System.Text.RegularExpressions.Regex.Matches(source[start..end], "case \"([^\"]+)\":")
            .Select(m => m.Groups[1].Value).ToHashSet();
        Assert.NotEmpty(handled);
        Assert.DoesNotContain(handled, name => !All.Any(e => e.Name == name && e.Kind == "special-form"));
    }

    private static string Root
    {
        get
        {
            var directory = AppContext.BaseDirectory;
            while (directory is not null && !File.Exists(Path.Combine(directory, "Lispish.slnx")))
                directory = Path.GetDirectoryName(directory);
            return directory ?? throw new InvalidOperationException("The repository was not found");
        }
    }
}
