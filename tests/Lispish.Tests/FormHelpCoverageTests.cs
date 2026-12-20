using Lispish;

namespace Lispish.Tests;

/// <summary>
/// What keeps editing help complete as the language grows. Signature help, completion of a form's keywords and of its name
/// all follow from the signature of a special form, which the evaluator's table requires; these tests check that each
/// signature can be read that way, and make whoever adds a special form decide what else the editor needs to know of it.
/// </summary>
public class FormHelpCoverageTests
{
    // The special forms that bind no names for the code inside them. A form that does is in CompletionScope.BindingForms, with
    // the code there that finds what it binds. A new special form is in neither until someone has thought which it is.
    private static readonly string[] BindNothing =
    [
        "quote", "quasiquote", "unquote", "unquote-splicing", "macroexpand-1", "macroexpand", "macroexpand-all", "defrecord",
        "defexception", "base", "raise-event", "defgeneric", "defprotocol", "await", "reflect", "namespaces", "types", "names",
        "modules", "lazy-seq", "new", "mutable-dict", "mutable-set", "set!", "add!", "remove!", "cast", "as", "typeof",
        "defunion-types", "throw", "raise-error", "check-on-error", "import", "require", "module", "needs", "if", "cond", "and",
        "or", "do"
    ];

    [Fact]
    public void EverySpecialFormIsEitherOneThatBindsNamesOrSaidToBindNone()
    {
        var undecided = Evaluator.SpecialForms.Except(CompletionScope.BindingForms).Except(BindNothing).Order().ToList();
        Assert.True(undecided.Count == 0,
            $"Special forms with no decision on the names they bind: {string.Join(", ", undecided)}. If one names what its body can see " +
            "(parameters, variables), teach CompletionScope.Locals and SymbolResolver about it and add it to CompletionScope.BindingForms; " +
            "otherwise add it to BindNothing here.");
        Assert.Empty(BindNothing.Intersect(CompletionScope.BindingForms));
        Assert.Empty(BindNothing.Except(Evaluator.SpecialForms)); // none of them has been removed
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
