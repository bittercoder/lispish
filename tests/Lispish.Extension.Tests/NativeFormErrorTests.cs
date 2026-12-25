namespace Lispish.Extension.Tests;

/// <summary>What a program's author sees when a native form is written wrongly, or given what it cannot use.</summary>
public class NativeFormErrorTests
{
    private const string Written = "for-range is written:\n\n    " +
        "(for-range (name from to) [:by step] [body...] [(until test)] [(then result...)])\n\n" +
        "For example: (for-range (i 0 10) (print i))";

    private static EvalException Failing(string source)
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
    }

    // The line under the source, and what is underlined.
    private static (string Under, string Label) Marked(EvalException error)
    {
        var lines = DiagnosticRenderer.Render(error).Split('\n');
        var at = Array.FindIndex(lines, l => l.Contains('^'));
        var source = lines[at - 1];
        var (start, length) = (lines[at].IndexOf('^'), lines[at].Count(c => c == '^'));
        return (source.Substring(start, length), lines[at][(start + length + 1)..]);
    }

    [Theory]
    [InlineData("(for-range)", "Missing part", "(for-range)", "(name from to) is missing from for-range")]
    [InlineData("(for-range i 0 3)", "Wrong part", "i", "this is not a list, as (name from to) is")]
    [InlineData("(for-range (i 0) i)", "Missing part", "(i 0)", "to is missing from the range")]
    [InlineData("(for-range () i)", "Missing part", "()", "name is missing from the range")]
    [InlineData("(for-range (i 0 3 4) i)", "Too many parts", "4", "this is one more than the range takes")]
    [InlineData("(for-range (5 0 3) i)", "Wrong part", "5", "this is not a name")]
    [InlineData("(for-range (i 0 3) :by)", "Missing part", ":by", "nothing is written after this")]
    [InlineData("(for-range (i 0 3) :by 1 :by 2)", "Too many parts", ":by", ":by is already given")]
    [InlineData("(for-range (i 0 3) (then i) (then i))", "Too many parts", "(then i)", "for-range takes one then clause")]
    [InlineData("(for-range (i 0 3) (then))", "Missing part", "(then)", "result is missing from then")]
    [InlineData("(for-range (i 0 3) (until))", "Missing part", "(until)", "test is missing from until")]
    [InlineData("(for-range (i 0 3) (until 1 2))", "Too many parts", "2", "this is one more than until takes")]
    public void ItIsReportedAtTheWrongPart(string source, string title, string under, string label)
    {
        var error = Failing(source);
        Assert.Equal(title, error.Diagnostic.Title);
        Assert.Equal((under, label), Marked(error));
        Assert.EndsWith(Written, DiagnosticRenderer.Render(error));
        Assert.StartsWith("for-range: ", error.Detail);
    }

    [Fact]
    public void AMisspelledOptionIsSuggested()
    {
        var error = Failing("(for-range (i 0 3) :byy 2 i)");
        Assert.Equal((":byy", "for-range has no :byy option"), Marked(error));
        Assert.Single(error.Diagnostic.Fixes);
        Assert.Equal("for-range: unknown option :byy (line 1, column 20)", error.Message);
        Assert.Equal("Did you mean :by?", error.Diagnostic.Hint);
    }

    [Fact]
    public void AValueOfTheWrongTypeIsUnderlinedWithWhatTheFormExpects()
    {
        var error = Failing("(define (f n)\n  (for-range (i 0 n) i))\n(f \"a\")");
        Assert.Equal(
            """
            error: Type mismatch
              ┌─ input:2:19
              │
            2 │   (for-range (i 0 n) i))
              │                   ^ this is a String

            The for-range form expects this argument to be of this type:

                Integer

            But this argument has this value:

                "a"

            A range counts in whole numbers, as in (for-range (i 0 10) ...).

            Called from:

                input:3:1, calling f
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
        Assert.Equal("for-range: expected Integer for to, got \"a\"", error.Detail);
    }

    [Fact]
    public void TheFormSaysInItsOwnWordsWhatItCannotUse()
    {
        var error = Failing("(for-range (i 0 3) :by 0 i)");
        Assert.Equal(("0", "this is 0"), Marked(error));
        Assert.Equal("for-range: the step cannot be 0 (line 1, column 24)", error.Message);
        Assert.Equal("Give :by a step that moves toward the end, such as 1 or -1.", error.Diagnostic.Hint);
    }

    [Fact]
    public void AProgramCanCatchAnErrorOfTheForm()
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        Assert.Equal("\"for-range: the step cannot be 0\"", evaluator.EvalAll(
            "(try (for-range (i 0 3) :by 0 i) (catch System.Exception e (.Detail e)))").ToSyntax());
    }
}

/// <summary>What whoever writes a form is told when it is written wrongly.</summary>
public class NativeFormMistakeTests
{
    private static string Refused(NativeForm form, string before = "")
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(before);
        return Assert.Throws<InvalidOperationException>(() => evaluator.DefineForm(form)).Message;
    }

    [Fact]
    public void ASignatureThatDoesNotAgreeWithThePartsIsRefused()
    {
        const string written = "the signature does not agree with the parts, which are written ";
        Assert.Equal(written + "(mine [body...])",
            Refused(Mine("(mine body...)", FormPart.Code("[body...]"))));
        Assert.Equal(written + "(mine x [:by value] [(then y)])", Refused(Mine("(mine x (then y) [:by n])",
            FormPart.Value("x"), FormPart.Option(":by", PartRole.Value), FormPart.Clause("then", FormPart.Code("y")))));
        Assert.Equal(written + "(mine (a b...) [c...])", Refused(Mine("(mine (a b) c...)",
            FormPart.Tuples("pairs", FormPart.Binds("a"), FormPart.Value("b")), FormPart.Code("[c...]"))));
    }

    [Fact]
    public void TuplesOfPartsThatMayBeLeftOutAreRefused() => Assert.Equal(
        "the tuples pairs are written in one list, of parts that are each written every time",
        Refused(Mine("(mine (a [b]...))", FormPart.Tuples("pairs", FormPart.Binds("a"), FormPart.Value("[b]")))));

    [Theory]
    [InlineData("by")]
    [InlineData(":")]
    public void AnOptionThatIsNotAKeywordIsRefused(string keyword) => Assert.Equal(
        $"an option is a keyword, written with its colon, not {keyword}",
        Refused(Mine($"(mine [{keyword} value])", FormPart.Option(keyword, PartRole.Value))));

    [Theory]
    [InlineData("my/loop")]
    [InlineData("true")]
    [InlineData("nil")]
    [InlineData(":loop")]
    [InlineData("12")]
    [InlineData("'x")]
    [InlineData("a\"b")]
    public void ANameThatAProgramCouldNotCallIsRefused(string name) => Assert.Equal(
        $"{name} cannot be the name of a form, as it is not read as a plain name",
        Refused(Mine($"({name})")));

    private static NativeForm Mine(string signature, params FormPart[] parts) => new()
    {
        Signature = signature, Doc = "A test's form.", Example = signature, Parts = parts,
        Run = static (_, _) => Step.Value(NilValue.Instance)
    };

    [Fact]
    public void ANameThatIsTakenIsRefused()
    {
        Assert.Equal("there is a form named if already", Refused(Mine("(if x)", FormPart.Value("x"))));
        Assert.Equal("map is defined already, and a form would hide it", Refused(Mine("(map x)", FormPart.Value("x"))));
        Assert.Equal("mine is defined already, and a form would hide it",
            Refused(Mine("(mine x)", FormPart.Value("x")), before: "(define mine 1)"));
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        Assert.Equal("there is a form named for-range already",
            Assert.Throws<InvalidOperationException>(() => evaluator.DefineForm(ForRange.Form)).Message);
    }

    [Fact]
    public void ASignatureWithNoNameIsRefused() => Assert.Equal(
        "a form's signature starts with ( and its name, not mine x", Refused(Mine("mine x", FormPart.Value("x"))));

    [Fact]
    public void PartsThatCannotBeMatchedAreRefused()
    {
        Assert.Equal("two parts of a list have one name",
            Refused(Mine("(mine x x)", FormPart.Value("x"), FormPart.Code("x"))));
        Assert.Equal("a required part follows an optional one",
            Refused(Mine("(mine [x] y)", FormPart.Value("[x]"), FormPart.Code("y"))));
        Assert.Equal("a part follows one that repeats, so would never be matched",
            Refused(Mine("(mine x... y)", FormPart.Value("x..."), FormPart.Code("y"))));
        Assert.Equal("a required part follows an optional one", Refused(
            Mine("(mine (x y))", FormPart.Group("pair", FormPart.Value("[x]"), FormPart.Code("y")))));
    }

    [Fact]
    public void AFaultInTheCodeOfAFormIsReportedAtTheForm()
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(FaultyForm.Form);
        var thrown = Assert.Throws<EvalException>(() => evaluator.EvalAll("\n  (faulty :throws)"));
        Assert.Equal("faulty: the disk is full (line 2, column 3)", thrown.Message);
        Assert.IsType<InvalidOperationException>(thrown.InnerException);
        Assert.Equal("1", evaluator.EvalAll(
            "(try (faulty :throws) (catch System.InvalidOperationException e 1))").ToSyntax());
        var misused = Assert.Throws<EvalException>(() => evaluator.EvalAll("(faulty :asks)"));
        Assert.Equal("faulty: how is not a value: evaluate it with the context", misused.Detail);
    }
}
