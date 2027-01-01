using Lispish.Extension.Tests;

namespace Lispish.Tests;

/// <summary>
/// What editing help knows of a native form, given an evaluator that has it. Nothing public hands one to the language
/// server yet, so this is here rather than with the tests of the public surface.
/// </summary>
[LooseByDefault]
public class NativeFormEditingTests
{
    private static Evaluator Make()
    {
        var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        evaluator.DefineForm(OtherForms.WithAll);
        evaluator.DefineForm(OtherForms.DefTwice);
        evaluator.DefineForm(Note);
        return evaluator;
    }

    // What is written after note is never run.
    private static readonly NativeForm Note = new()
    {
        Signature = "(note text...)",
        Doc = "Keeps what is written, and gives nil.",
        Example = "(note a b)",
        Parts = [FormPart.Data("text...")],
        Run = static (_, _) => Step.Value(NilValue.Instance)
    };

    private static string Checked(string source)
    {
        using var folder = new ScriptFolder();
        var said = new StringWriter();
        Check.Run(folder.Write("main.lsp", source), said, said, make: Make);
        return said.ToString().ReplaceLineEndings("\n");
    }

    [Fact]
    public void CheckReportsOneThatIsWrittenWronglyWithoutRunningIt()
    {
        var said = Checked("(defn f []\n  (for-range [i 0] 1))\n");
        Assert.Contains("to is missing from the range", said);
        Assert.Contains("main.lsp:2:14", said);
    }

    [Theory]
    [InlineData("(for-range [i 0 3] (print i))\n")]
    [InlineData("(for-range [i 0 3] (until (= i 2)) (then (+ i 1)))\n")]
    [InlineData("(defn f [n] (for-range [i 0 n] :by 2 (def twice (* i 2)) (print twice)))\n(f 4)\n")]
    [InlineData("(with-all [x 1 y 2] (+ x y))\n")]
    [InlineData("(def-twice width 21)\n(print width)\n")]
    [InlineData("(defn f [] (def-twice height 21) height)\n(f)\n")]
    public void CheckKnowsTheNamesItBinds(string source) => Assert.Equal("Checked 1 file: no problems.\n", Checked(source));

    [Theory]
    // A value is evaluated before the form is run, so it does not see the name.
    [InlineData("(for-range [i 0 i] (print i))\n", "'i' is not defined", "main.lsp:1:17")]
    [InlineData("(with-all [x 1 y x] (+ x y))\n", "'x' is not defined", "main.lsp:1:18")]
    // The name is not seen after the form.
    [InlineData("(for-range [i 0 3] 1)\n(print i)\n", "'i' is not defined", "main.lsp:2:8")]
    public void CheckStillReportsWhatIsNotBound(string source, string message, string at)
    {
        var said = Checked(source);
        Assert.Contains(message, said);
        Assert.Contains(at, said);
    }

    // What is in a list of the form's parts is not a call, even where a name in it is that of a function.
    [Fact]
    public void CheckDoesNotTakeAListOfPartsForACall() =>
        Assert.Equal("Checked 1 file: no problems.\n", Checked("(for-range [first 0 3] (print first))\n"));

    [Fact]
    public void CheckFindsNothingWrongInWhatIsOnlyData() =>
        Assert.Equal("Checked 1 file: no problems.\n", Checked("(note (if) (let x) (first 1 2) (nope))\n"));

    // A program's own definition of the name is what the name means, so its arguments are ordinary code.
    [Fact]
    public void CheckLeavesAProgramsOwnDefinitionAlone() =>
        Assert.Contains("'i' is not defined", Checked("(defn for-range [a b] b)\n(for-range [list i] 1)\n"));

    [Fact]
    public void CompletionAndSignatureHelpKnowIt()
    {
        using var evaluator = Make();
        Assert.Contains("for-range", new Completer(evaluator).Complete("(for-r", 6).Items);
        Assert.Equal(ForRange.Form.Signature, evaluator.Brief("for-range"));
    }
}
