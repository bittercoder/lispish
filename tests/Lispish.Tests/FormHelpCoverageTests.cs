using Lispish;

namespace Lispish.Tests;

/// <summary>
/// What keeps editing help complete as the language grows. Signature help, completion of a form's keywords and of its name
/// all follow from the signature of a special form, which the evaluator's table requires; these tests check that each
/// signature can be read that way.
/// </summary>
public class FormHelpCoverageTests
{
    // Completion finds what a special form binds from its parts, so a new one needs no word of it here or in
    // CompletionScope. These are the few it goes to by name, which must still be forms that say they bind.
    [Fact]
    public void EverySpecialFormThatCompletionKnowsByNameSaysWhatItBinds()
    {
        var byName = CompletionScope.BindingForms.Intersect(Evaluator.SpecialForms)
            .Where(name => !Evaluator.SpecialFormOf(name)!.Scopes).Order().ToList();
        Assert.Empty(byName);
    }

    [Fact]
    public void EverySpecialFormsSignatureReadsAsTheFormItIs()
    {
        foreach (var name in Evaluator.SpecialForms)
        {
            var signature = Evaluator.SpecialFormOf(name)!.Signature;
            var ways = FormHelp.Alternatives(signature);
            Assert.True(ways.Count > 0, $"The signature of {name} has no form written in brackets: {signature}");
            foreach (var way in ways)
                Assert.True(FormHelp.Parse(way).Name == name, $"A way of writing {name} in its signature begins with another name: {way}");
        }
    }

    [Fact]
    public void EveryMemberFormsSignatureReadsAsTheFormItIs()
    {
        foreach (var (body, members) in FormHelp.Bodies)
        {
            Assert.Equal(members.Length, members.Select(m => m.Head).Distinct().Count());
            foreach (var member in members)
            {
                Assert.Equal(member.Head, FormHelp.Parse(Assert.Single(FormHelp.Alternatives(member.Signature))).Name);
                Assert.False(string.IsNullOrWhiteSpace(member.Doc), $"{member.Head} in {body} has no doc");
            }
        }
    }

    [Fact]
    public void EveryBodyIsOneOfTheSpecialForms() => Assert.Empty(FormHelp.Bodies.Keys.Except(Evaluator.SpecialForms));

    [Fact]
    public void EveryMacroWithKeywordsOfItsOwnIsAMacro()
    {
        using var evaluator = new Evaluator();
        foreach (var name in Completer.MacroKeywords.Keys)
            Assert.True(evaluator.Describe(name) is ("macro", _), $"{name} has keywords listed but is not a macro");
    }
}
