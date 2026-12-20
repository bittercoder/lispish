using Lispish;

namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public class PrintResultTests
{
    [Fact]
    public void AResultStartsOnAFreshLineAfterPrint()
    {
        var original = Console.Out;
        var output = new StringWriter { NewLine = "\n" };
        try
        {
            Console.SetOut(output);
            Repl.Run(new StringReader("(print \"hello\")\n"), Console.Out);
        }
        finally { Console.SetOut(original); }

        Assert.Contains("hello\nnil\n", output.ToString());
    }
}
