using Lispish.Extension.Tests;

namespace Lispish.Tests;

/// <summary>Which part of a form the cursor is at, told by the form's parts rather than by counting what is written.</summary>
public class NativeFormSignatureTests
{
    [Theory]
    [InlineData("(for-range |", "(name from to)")]
    [InlineData("(for-range (i 0 3) |", "[body...]")]
    [InlineData("(for-range (i 0 3) :by |", "[:by step]")]
    [InlineData("(for-range (i 0 3) :by 2 |", "[body...]")]
    [InlineData("(for-range (i 0 3) (print i) (print i) |", "[body...]")]
    [InlineData("(for-range (i 0 3) (then i|", "[(then result...)]")]
    [InlineData("(for-range (i 0 3) (until false) |", "[body...]")]
    public void TheActiveParameterIsThePartAtTheCursor(string marked, string parameter)
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        var cursor = marked.IndexOf('|');
        var line = new SignatureHelper(evaluator).At(marked.Remove(cursor, 1), cursor)!;
        Assert.Equal(ForRange.Form.Signature, line.Label);
        var (start, end) = line.Parameters[line.Active];
        Assert.Equal(parameter, line.Label[start..end]);
    }

    [Fact]
    public void AProgramsOwnDefinitionOfTheNameIsCountedAsACall()
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        const string text = "(define (for-range a b c) a)\n(for-range 1 :by ";

        var line = new SignatureHelper(evaluator).At(text, text.Length)!;

        Assert.Equal("(for-range a b c)", line.Label);
        Assert.Equal(2, line.Active);
    }
}
