using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Lispish.Tests;

/// <summary>What asks about code does so through the checker, so that the language server can change behind it.</summary>
public partial class CheckerBoundaryTests
{
    [GeneratedRegex(@"\bnew\s+((Lispish\.)?LanguageServer\.)?Server\s*\(|\bServer\s+\w+\s*=\s*new\s*\(|\bServer\s*\.\s*ForCheck\b")]
    private static partial Regex Construction();

    [Fact]
    public void OnlyTheLanguageServerMakesAServer()
    {
        var sources = Path.Combine(Root(), "src");
        var inside = Path.Combine(sources, "Lispish", "LanguageServer") + Path.DirectorySeparatorChar;

        var found = Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.StartsWith(inside, StringComparison.Ordinal)
                           && Construction().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(sources, file));

        Assert.Empty(found);
    }

    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(here, "..", "..", ".."));
}
