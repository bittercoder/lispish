using Lispish.Extension.Tests;

namespace Lispish.Tests;

/// <summary>How a form that is not known by name is laid out and coloured, going by its parts.</summary>
public class NativeFormLayoutTests
{
    private static Evaluator Make()
    {
        var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        evaluator.DefineForm(OtherForms.WithAll);
        return evaluator;
    }

    private static string Format(string source)
    {
        using var evaluator = Make();
        return Formatter.Format(source, null, evaluator.Forms);
    }

    [Theory]
    // The body is indented, and what comes before it is further in.
    [InlineData("(for-range (i 0 3)\n  (print i)\n  (then i))\n")]
    [InlineData("(for-range\n    (i 0 3)\n  (print i))\n")]
    // A list of names and values is not a call, so what is in it lines up.
    [InlineData("(with-all (x 1\n           y 2)\n  (+ x y))\n")]
    // A clause with a body of its own is indented as one.
    [InlineData("(try (f)\n  (catch Exception e\n    (print e)))\n")]
    public void IndentsByTheParts(string formatted)
    {
        var crooked = string.Join('\n', formatted.Split('\n').Select(line => line.TrimStart()));
        Assert.Equal(formatted, Format(crooked));
    }

    [Fact]
    public void AProgramsOwnDefinitionOfTheNameIsLaidOutAsACall() =>
        Assert.Equal(
            "(define (for-range a b) a)\n(for-range (list 1)\n           2)\n",
            Format("(define (for-range a b) a)\n(for-range (list 1)\n2)\n"));

    [Fact]
    public void TheNameThatAFormBindsIsNotColouredAsACall()
    {
        using var evaluator = Make();
        const string source = "(for-range (i 0 3) (print i))";
        var styles = Highlighter.Classify(source, names: false, evaluator.Forms);
        Assert.Equal(Style.Head, styles[1]);
        Assert.Equal(Style.Plain, styles[source.IndexOf('i', 11)]);
        Assert.Equal(Style.Head, styles[source.IndexOf("print", StringComparison.Ordinal)]);
    }
}
