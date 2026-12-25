using Lispish;

namespace Lispish.Tests;

/// <summary>
/// A special form's descriptor says what parts it has and gives an example of it, and the errors about how it is written
/// are made from those.
/// </summary>
public class FormDescriptionTests
{
    private static Evaluator With(Evaluator.SpecialForm form) =>
        new(Core.Definitions, Evaluator.CoreForms.With("mine", form));

    private static Evaluator.SpecialForm Mine() => new("(mine thing [other])", "A test's form.")
    {
        Parts = [new FormPart("thing"), new FormPart("other one") { Optional = true }],
        Example = "(mine 1)",
        Evaluate = static (context, form) => throw context.Misshapen(form)
    };

    private static string Shown(Evaluator evaluator, string source) =>
        DiagnosticRenderer.Render(Assert.Throws<EvalException>(() => evaluator.EvalAll(source))) + "\n";

    [Theory]
    [InlineData("(mine)", "mine needs a thing")]
    [InlineData("(mine 1 2 3)", "this is one more than mine takes")]
    public void AnAddedFormsErrorsComeFromItsDescription(string source, string label)
    {
        using var evaluator = With(Mine());
        var shown = Shown(evaluator, source);
        Assert.Contains(label, shown);
        Assert.Contains("mine is written:\n\n    (mine thing [other])\n", shown);
        Assert.Contains("For example: (mine 1)", shown);
    }

    // The message is made from the signature, with and without what may be left out.
    [Fact]
    public void TheMessageSaysHowTheFormIsWritten()
    {
        using var evaluator = With(Mine());
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(mine)"));
        Assert.Equal("mine expects (mine thing) or (mine thing other)", error.Detail);
    }

    [Theory]
    [InlineData("if", "test value-for-when-it-is-true value-for-when-it-is-not?")]
    [InlineData("do", "expr*?")]
    [InlineData("and", "expr*?")]
    [InlineData("or", "expr*?")]
    [InlineData("lazy-seq", "body*")]
    public void TheControlFormsSayWhatTheirPartsAre(string name, string parts)
    {
        var form = Evaluator.CoreForms.Find(name)!;
        Assert.Equal(parts, string.Join(" ", form.Parts!.Select(p =>
            p.Name.Replace(' ', '-') + (p.Repeats ? "*" : "") + (p.Optional ? "?" : ""))));
        Assert.All(form.Parts!, p => Assert.Equal(PartRole.Evaluated, p.Role));
    }

    // An example shows the form, so has as many parts as the form takes.
    [Fact]
    public void EveryExampleFitsTheParts()
    {
        foreach (var name in Evaluator.SpecialForms)
        {
            var form = Evaluator.CoreForms.Find(name)!;
            if (form.Example is not { } example || form.Parts is not { } parts) continue;
            var written = (List)Parser.Parse(FormHelp.Alternatives(example)[0]);
            Assert.Equal(name, written.First.ToSyntax());
            Assert.True(written.Count - 1 >= parts.Count(p => !p.Optional), example);
            Assert.True(parts.Any(p => p.Repeats) || written.Count - 1 <= parts.Count, example);
        }
    }

    // A form has one description, its descriptor; the other tables are for what is not a special form.
    [Fact]
    public void TheShapeTablesNameNoSpecialForm()
    {
        Assert.Empty(Evaluator.OtherShapeNames.Intersect(Evaluator.SpecialForms));
    }

    private static Evaluator.SpecialForm Positional() => new("(mine first then [else])", "A test's form.")
    {
        Parts =
        [
            new FormPart("first thing"),
            new FormPart("second") { Word = "then" },
            new FormPart("third") { Word = "else", Optional = true }
        ],
        Check = static (context, form) => context.CheckParts(form),
        Evaluate = static (_, _) => Step.Value(new StringValue("ran"))
    };

    [Theory]
    [InlineData("(mine)", "mine needs a first thing")]
    [InlineData("(mine 1)", "mine needs a second too")]
    [InlineData("(mine 1 2 3 4)", "this is one more than mine takes")]
    [InlineData("(mine 1 then 2)", "then is not a word to write")]
    public void AFormCanBeCheckedByItsPartsAlone(string source, string label)
    {
        using var evaluator = With(Positional());
        Assert.Contains(label, Shown(evaluator, source));
    }

    [Theory]
    [InlineData("(mine 1 2)")]
    [InlineData("(let (then 2) (mine 1 then))")]
    public void AFormThatIsWrittenAsItsPartsSayIsRun(string source)
    {
        using var evaluator = With(Positional());
        Assert.Equal("\"ran\"", evaluator.EvalAll(source).ToSyntax());
    }

    [Theory]
    [InlineData("(lazy-seq)")]
    [InlineData("(if true)")]
    public void AnEditorIsToldOfAMissingPart(string source)
    {
        using var evaluator = new Evaluator();
        Assert.NotNull(evaluator.ShapeError((List)Parser.Parse(source), []));
    }

    [Theory]
    [InlineData("(do expr 1)", "expr is the name of a part of do")]
    [InlineData("(and expr 1)", "expr is the name of a part of and")]
    [InlineData("(typeof Type System.Int32)", "Type is the name of a part of typeof")]
    public void APartsNameWrittenBeforeItIsExplained(string source, string explanation)
    {
        using var evaluator = new Evaluator();
        Assert.Contains(explanation, Shown(evaluator, source));
    }

    // The words that may be taken for a part's name are the descriptor's too.
    [Theory]
    [InlineData("do", "expr body")]
    [InlineData("and", "expr")]
    [InlineData("or", "expr")]
    public void TheWordsForAPartAreTheDescriptors(string name, string words) =>
        Assert.Equal(words, string.Join(" ", Evaluator.CoreForms.Find(name)!.WrittenParts!));
}
