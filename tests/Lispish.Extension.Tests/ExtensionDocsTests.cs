using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Lispish.Extension.Tests;

/// <summary>The page on writing an extension shows what is compiled and run here.</summary>
public class ExtensionDocsTests
{
    internal static string Root([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "..");

    private static List<string> Fences(string language) =>
    [
        .. Regex.Matches(File.ReadAllText(Path.Combine(Root(), "site", "extensions.md")).ReplaceLineEndings("\n"),
                $"^```{language}[^\n]*\n(.*?)^```$", RegexOptions.Multiline | RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value.TrimEnd('\n'))
    ];

    private static string File_(string project, string name) =>
        File.ReadAllText(Path.Combine(Root(), "tests", project, name)).ReplaceLineEndings("\n");

    [Fact]
    public void TheCodeOnThePageIsTheCodeThatIsCompiled()
    {
        var compiled = File_("Lispish.Extension.Example", "Inventory.cs")
            + File_("Lispish.Extension.Tests", "ExtensionDocsTests.cs").Replace("\n        ", "\n");

        Assert.All(Fences("csharp"), fence => Assert.Contains(fence, compiled));
    }

    [Fact]
    public void TheHostCodeOnThePageRuns()
    {
        var output = new StringWriter();
        var was = Console.Out;
        Console.SetOut(output);
        try
        {
        using var evaluator = new Evaluator();
        evaluator.Use(new Inventory());
        evaluator.EvalAll("""
            (restock "apple" 3)
            (when-in-stock "apple"
              (println (await (price "apple"))))
            """);
        }
        finally
        {
            Console.SetOut(was);
        }

        Assert.Equal("5\n", output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void TheErrorOnThePageIsTheOneShown()
    {
        using var evaluator = new Evaluator();
        evaluator.Use(new Inventory());

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(restock \"apple\" \"three\")"));

        Assert.Equal(Fences("text").Single(), DiagnosticRenderer.Render(error).TrimEnd());
    }
}
