using Lispish.Extension.Tests;

namespace Lispish.Tests;

/// <summary>
/// What editing help knows of a native form, given an evaluator that has it. Nothing public hands one to the language
/// server yet, so this is here rather than with the tests of the public surface.
/// </summary>
public class NativeFormEditingTests
{
    private static Evaluator Make()
    {
        var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        return evaluator;
    }

    private static string Checked(string source)
    {
        var folder = Directory.CreateTempSubdirectory("lispish-native-").FullName;
        try
        {
            var file = Path.Combine(folder, "main.lsp");
            File.WriteAllText(file, source);
            var said = new StringWriter();
            Check.Run(file, said, said, make: Make);
            return said.ToString().ReplaceLineEndings("\n");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void CheckReportsOneThatIsWrittenWronglyWithoutRunningIt()
    {
        var said = Checked("(define (f)\n  (for-range (i 0) 1))\n");
        Assert.Contains("to is missing from the range", said);
        Assert.Contains("main.lsp:2:14", said);
    }

    // The editor's own walk of what names mean does not read parts yet, so the name a native form binds is one that
    // nothing defines.
    [Fact]
    public void CheckDoesNotYetKnowTheNameItBinds() =>
        Assert.Contains("'i' is not defined", Checked("(for-range (i 0 3) (print i))\n"));

    [Fact]
    public void CompletionAndSignatureHelpKnowIt()
    {
        using var evaluator = Make();
        Assert.Contains("for-range", new Completer(evaluator).Complete("(for-r", 6).Items);
        Assert.Equal(ForRange.Form.Signature, evaluator.Brief("for-range"));
    }
}
