using System.Diagnostics;

namespace Lispish.Tests;

/// <summary>examples/coffee-shop/shop.lsp says the same whichever order its transactions commit in.</summary>
public class CoffeeShopExampleTests
{
    [Fact]
    public async Task TheShopSellsWhatItsStockAllows()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Lispish.slnx"))) root = Path.GetDirectoryName(root)!;
        var script = Path.Combine(root, "examples/coffee-shop/shop.lsp");

        var start = BuiltLispish.StartInfo(script);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        using var run = Process.Start(start)!;
        var errors = run.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var output = await run.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await run.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Equal("", await errors);
        Assert.Equal(
            """
            Sold: 3 lattes and 2 espressos
            Takings: 21
            Stock: 0 beans and 0 milk
            Journal entries: 5
            A latte, or else: :espresso
            One more: :sold-out

            """.ReplaceLineEndings("\n"),
            output.ReplaceLineEndings("\n"));
    }
}
