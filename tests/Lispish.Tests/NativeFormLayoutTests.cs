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

    // A line of a list in which parts are written over and over starts a new time round.
    [Theory]
    [InlineData(PartRole.Binds)]
    [InlineData(PartRole.Value)]
    public void BreaksTuplesBetweenOneTimeRoundAndTheNext(PartRole first)
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(new NativeForm
        {
            Signature = "(rows (name from to...) body...)",
            Doc = "Rows of three.",
            Example = "(rows (a 1 2) a)",
            Parts =
            [
                FormPart.Tuples("rows", first == PartRole.Binds ? FormPart.Binds("name") : FormPart.Value("name"),
                    FormPart.Value("from"), FormPart.Value("to")),
                FormPart.Code("body...")
            ],
            Run = static (context, _) => Step.Value(NilValue.Instance)
        });

        var formatted = Formatter.Format("(rows (alpha 1111 2222 bravo 3333 4444 charlie 5555 6666)\n  0)\n", 30,
            evaluator.Forms);

        Assert.Equal("(rows (alpha 1111 2222\n       bravo 3333 4444\n       charlie 5555 6666)\n  0)\n", formatted);
    }

    [Fact]
    public void AFormCannotTakeANameThatStartsLispSlash()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<InvalidOperationException>(() => evaluator.DefineForm(new NativeForm
        {
            Signature = "(lisp/mine x)", Doc = "A test's form.", Example = "(lisp/mine 1)", Parts = [FormPart.Code("x")],
            Run = (context, call) => Step.Value(NilValue.Instance)
        }));
        Assert.Equal("lisp/mine cannot be the name of a form, as it is not read as a plain name",
            error.Message);
    }
}
