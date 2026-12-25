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
}
