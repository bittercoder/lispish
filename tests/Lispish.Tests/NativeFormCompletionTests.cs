using Lispish.Extension.Tests;

namespace Lispish.Tests;

/// <summary>What completion offers inside forms that it does not know by name, going by their parts.</summary>
public class NativeFormCompletionTests
{
    private static Completions Complete(string marked)
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        evaluator.DefineForm(OtherForms.WithAll);
        evaluator.DefineForm(OtherForms.DefTwice);
        var cursor = marked.IndexOf('|');
        return new Completer(evaluator).Complete(marked.Remove(cursor, 1), cursor);
    }

    [Theory]
    [InlineData("(for-range (index 0 3) (print ind|")]
    [InlineData("(for-range (index 0 3) :by 1 (until (= ind|")]
    [InlineData("(for-range (index 0 3) (then ind|")]
    [InlineData("(with-all (index 1 other 2) ind|")]
    [InlineData("(def-twice index 1)\n(print ind|")]
    public void OffersTheNamesThatAFormBinds(string marked) => Assert.Contains("index", Complete(marked).Items);

    [Theory]
    // A value does not see the names, nor does what comes after the form.
    [InlineData("(for-range (index 0 ind|")]
    [InlineData("(with-all (index 1 other ind|")]
    [InlineData("(for-range (index 0 3) 1)\n(print ind|")]
    public void OffersNoNameThatIsNotSeen(string marked) => Assert.DoesNotContain("index", Complete(marked).Items);

    [Theory]
    [InlineData("(for-range (i 0 3) (unt|", "until")]
    [InlineData("(for-range (i 0 3) (th|", "then")]
    [InlineData("(try (f) (cat|", "catch")]
    public void OffersTheWordsOfAFormsClauses(string marked, string clause) =>
        Assert.Contains(clause, Complete(marked).Items);

    [Fact]
    public void OffersTheOptionsOfAForm() => Assert.Contains(":by", Complete("(for-range (i 0 3) :|").Items);

    // What a host's form defines is offered as the kind of thing its part says it is.
    [Theory]
    [InlineData(DefinitionKind.Value, "value")]
    [InlineData(DefinitionKind.Function, "function")]
    [InlineData(DefinitionKind.Class, "class")]
    public void OffersWhatAFormDefinesAsItsKind(DefinitionKind kind, string offered)
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(new NativeForm
        {
            Signature = "(def-thing name)",
            Doc = "Defines a thing.",
            Example = "(def-thing widget)",
            Parts = [FormPart.Defines("name", kind)],
            Run = static (context, _) => Step.Value(NilValue.Instance)
        });
        const string text = "(def-thing widget)\n(print wid";

        var completions = new Completer(evaluator).Complete(text, text.Length);

        Assert.Equal(offered, completions.Kind(completions.Items.ToList().IndexOf("widget")));
    }

    [Fact]
    public void OffersNoClauseWordWhereTheProgramHasItsOwnDefinitionOfTheName() =>
        Assert.DoesNotContain("until", Complete("(define (for-range x) x)\n(for-range (unt|").Items);

    [Theory]
    [InlineData("(define total (+ 1 |")]
    [InlineData("(define total |")]
    public void TheNameBeingDefinedIsNotALocalOfItsValue(string marked)
    {
        var cursor = marked.IndexOf('|');
        var text = marked.Remove(cursor, 1);

        var locals = CompletionScope.Locals(text, Syntax.Of(text), cursor, cursor, Evaluator.CoreForms);

        Assert.DoesNotContain("total", locals.Select(l => l.Name));
    }
}
