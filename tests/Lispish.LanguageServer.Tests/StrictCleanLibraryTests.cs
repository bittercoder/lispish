using System.Text.RegularExpressions;

namespace Lispish.LanguageServer.Tests;

/// <summary>
/// Holds that strict mode finds nothing wrong with the library files. It reads the recorded findings, which
/// <see cref="GoldenFindingsTests"/> holds to what is found, so that re-recording them cannot hide a file that stopped
/// being clean.
/// </summary>
public sealed partial class StrictCleanLibraryTests
{
    [Fact]
    public void Every_library_file_is_strict_clean()
    {
        var golden = Path.Combine(GoldenFindingsTests.Root, "tests", "Lispish.LanguageServer.Tests", "Goldens", "library.txt");
        var unclean = new SortedSet<string>(StringComparer.Ordinal);
        var file = "";
        foreach (var line in File.ReadLines(golden))
            if (line.StartsWith("== ", StringComparison.Ordinal)) file = line[3..];
            else if (StrictProblem().IsMatch(line)) unclean.Add(file);

        Assert.Empty(unclean);
    }

    [GeneratedRegex("^(strict|both) [^ ]+ (error|warning) ")]
    private static partial Regex StrictProblem();
}
