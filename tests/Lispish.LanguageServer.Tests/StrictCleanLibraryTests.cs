using System.Text.RegularExpressions;

namespace Lispish.LanguageServer.Tests;

/// <summary>
/// Holds the library files that strict mode finds nothing wrong with. It reads the recorded findings, which
/// <see cref="GoldenFindingsTests"/> holds to what is found, so that re-recording them cannot hide a file that stopped
/// being clean.
/// </summary>
public sealed partial class StrictCleanLibraryTests
{
    // The files that are not yet strict-clean. Take a file out once it is; do not add one.
    private static readonly string[] NotYetClean =
    [
        "src/Lispish.Web/web.lsp",
        "src/Lispish/lib/core/binding.lsp",
        "src/Lispish/lib/core/broadcast.lsp",
        "src/Lispish/lib/core/ch.lsp",
        "src/Lispish/lib/core/channel-processes.lsp",
        "src/Lispish/lib/core/channels.lsp",
        "src/Lispish/lib/core/collections.lsp",
        "src/Lispish/lib/core/display.lsp",
        "src/Lispish/lib/core/flow-macros.lsp",
        "src/Lispish/lib/core/flow-render.lsp",
        "src/Lispish/lib/core/flow-run.lsp",
        "src/Lispish/lib/core/flow-svg.lsp",
        "src/Lispish/lib/core/flow-transform.lsp",
        "src/Lispish/lib/core/flow.lsp",
        "src/Lispish/lib/core/format-cl.lsp",
        "src/Lispish/lib/core/format-clojure.lsp",
        "src/Lispish/lib/core/format-dotnet.lsp",
        "src/Lispish/lib/core/lists.lsp",
        "src/Lispish/lib/core/match.lsp",
        "src/Lispish/lib/core/ordering.lsp",
        "src/Lispish/lib/core/patterns.lsp",
        "src/Lispish/lib/core/processes.lsp",
        "src/Lispish/lib/core/sequences.lsp",
        "src/Lispish/lib/core/servers.lsp",
        "src/Lispish/lib/core/supervisors.lsp",
        "src/Lispish/lib/core/unions.lsp",
        "src/Lispish/lib/frames.lsp",
        "src/Lispish/lib/stm.lsp",
        "src/Lispish/Typing/Effects.lsp",
        "src/Lispish/Typing/TypeOperators.lsp",
    ];

    [Fact]
    public void Only_the_listed_library_files_are_not_strict_clean()
    {
        var golden = Path.Combine(GoldenFindingsTests.Root, "tests", "Lispish.LanguageServer.Tests", "Goldens", "library.txt");
        var unclean = new SortedSet<string>(StringComparer.Ordinal);
        var file = "";
        foreach (var line in File.ReadLines(golden))
            if (line.StartsWith("== ", StringComparison.Ordinal)) file = line[3..];
            else if (StrictProblem().IsMatch(line)) unclean.Add(file);

        Assert.Equal(NotYetClean.Order(StringComparer.Ordinal), unclean);
    }

    [GeneratedRegex("^(strict|both) [^ ]+ (error|warning) ")]
    private static partial Regex StrictProblem();
}
