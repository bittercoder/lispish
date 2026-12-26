using Lispish;

namespace Lispish.Tests;

/// <summary>A form's items matched against the parts that its descriptor gives, as a tree.</summary>
public class FormNodeTests
{
    private static FormNode Analyse(string source)
    {
        var form = (List)Parser.Parse(source);
        return FormNode.Of(form, Evaluator.SpecialFormOf(((Symbol)form.First).Name)!);
    }

    private static string Show(IEnumerable<PartNode> parts) => string.Join(" ", parts.Select(p =>
        p.Members is null
            ? $"{p.Index}:{p.Code.ToSyntax()}:{p.Part.Role}"
            : $"{p.Index}:({Show(p.Members)})"));

    [Fact]
    public void EachItemIsGivenItsPart() =>
        Assert.Equal("1:a:Value 2:b:Code 3:c:Code", Show(Analyse("(if a b c)").Parts));

    [Fact]
    public void AGroupHasItsItemsAsMembers()
    {
        var node = Analyse("(let (x 1 y 2) (f x))");
        Assert.Equal("1:(0:x:Binds 1:1:Code 2:y:Binds 3:2:Code) 2:(f x):Code", Show(node.Parts));
    }

    [Fact]
    public void ANameBoundAfterItsValueIsNotedOnTheValue()
    {
        var bindings = Analyse("(let (x 1) x)").Parts[0].Members!;
        Assert.Null(bindings[0].NameBoundAfter);
        Assert.Same(bindings[0], bindings[1].NameBoundAfter);
    }

    [Fact]
    public void TheWordThatStartsAClauseIsNotAMember()
    {
        var clause = Analyse("(try a (finally b))").Parts[1];
        Assert.Equal("1:b:Code", Show(clause.Members!));
    }

    [Fact]
    public void AFormIsAnalysedOnce()
    {
        var form = (List)Parser.Parse("(if a b)");
        var descriptor = Evaluator.SpecialFormOf("if")!;
        Assert.Same(FormNode.Of(form, descriptor), FormNode.Of(form, descriptor));
    }

    [Fact]
    public void AnotherDescriptorGivesAnotherAnalysis()
    {
        var form = (List)Parser.Parse("(if a b)");
        var first = FormNode.Of(form, Evaluator.SpecialFormOf("if")!);
        var second = FormNode.Of(form, Evaluator.SpecialFormOf("do")!);
        Assert.NotSame(first, second);
        Assert.Same(Evaluator.SpecialFormOf("do"), second.Form);
    }
}
