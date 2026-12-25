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

    private static Evaluator.SpecialForm Mine() => Evaluator.CheckedByParts(new("(mine thing [other])", "A test's form.")
    {
        Parts = [new FormPart("thing"), new FormPart("other one") { Optional = true }],
        Example = "(mine 1)",
        Evaluate = static (_, _) => Step.Value(NilValue.Instance)
    });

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
    public void TheControlFormsSayWhatTheirPartsAre(string name, string parts) =>
        Assert.Equal(parts, string.Join(" ", Evaluator.CoreForms.Find(name)!.Parts!.Select(p =>
            p.Name.Replace(' ', '-') + (p.Repeats ? "*" : "") + (p.Optional ? "?" : ""))));

    // Forms that the names and number of parts would not tell the truth of say how many there are besides.
    [Theory]
    [InlineData("define", "name:Binds value:Value")]
    [InlineData("cond", "test-and-result*:Code")]
    [InlineData("defexception", "name:Binds rest*:Data")]
    [InlineData("import", "type-or-namespace*:Data")]
    [InlineData("require", "path:Value :as:Data :refer:Data :rename:Data option*:Value")]
    [InlineData("module", "name:Data export*:Data")]
    [InlineData("raise-error", "message:Value :blame:Data option*:Value")]
    [InlineData("reflect", "type:Data option*:Value")]
    [InlineData("types", "namespace:Value option*:Value")]
    public void AFormSaysWhichOfItsPartsAreEvaluated(string name, string parts)
    {
        var form = Evaluator.CoreForms.Find(name)!;
        Assert.Equal(parts, string.Join(" ", form.Parts!.Select(p =>
            p.Name.Replace(' ', '-') + (p.Repeats ? "*" : "") + ":" + p.Role)));
    }

    // The forms whose values are found without matching their parts, each time one that has an await is run.
    [Theory]
    [InlineData("cast", "One 2")]
    [InlineData("as", "One 2")]
    [InlineData("throw", "One 1")]
    [InlineData("macroexpand", "One 1")]
    [InlineData("new", "FromOn 2")]
    [InlineData("base", "FromOn 2")]
    [InlineData("set!", "PlaceThenValue 2")]
    [InlineData("add!", "PlaceThenValue 2")]
    [InlineData("raise-event", "General 0")]
    [InlineData("raise-error", "General 0")]
    public void ASimpleFormsValuesAreFoundOnce(string name, string where)
    {
        var form = Evaluator.CoreForms.Find(name)!;
        Assert.Equal(where, $"{form.Shape} {form.ValuesAt}");
    }

    // A part is what it is to macro expansion and to await, so a form that is added needs nothing else done for it.
    [Fact]
    public async Task AnAddedFormIsWalkedAsItsPartsSay()
    {
        var mine = new Evaluator.SpecialForm("(mine thing name)", "A test's form.")
        {
            Parts =
            [
                new FormPart("thing") { Role = PartRole.Value },
                new FormPart("name") { Role = PartRole.Data }
            ],
            Evaluate = static (context, form) => Step.Value(context.Eval(form[1]))
        };
        using var evaluator = With(mine);
        evaluator.EvalAll("(defmacro mac (v & more) v)");

        Assert.Equal("(mine 1 (mac 2))", evaluator.EvalAll("(macroexpand-all '(mine (mac 1) (mac 2)))").ToSyntax());
        var task = (Task<object>)((DotNetObject)evaluator.EvalAll(
            "(define-async (f) (mine (await (System.Threading.Tasks.Task:FromResult 3)) other)) (f)")).Value;
        Assert.Equal(3L, await task);
    }

    // Parts may be grouped, as a list of pairs is, and a clause found by the word it starts with.
    [Fact]
    public void AnAddedFormCanGroupItsParts()
    {
        var mine = new Evaluator.SpecialForm("(mine (name value...) body... (also code...))", "A test's form.")
        {
            Parts =
            [
                CoreFormParts.Group("list of names and values", FormPart.Data("name"), FormPart.Code("value")),
                CoreFormParts.AnyClause("also", FormPart.Code("code...")),
                FormPart.Code("body...")
            ],
            Evaluate = static (_, _) => Step.Value(NilValue.Instance)
        };
        using var evaluator = With(mine);
        evaluator.EvalAll("(defmacro mac (v & more) v) (defmacro also (v & more) :expanded)");

        Assert.Equal("(mine (a 1 b 2) 3 (also 4))", evaluator.EvalAll(
            "(macroexpand-all '(mine ((mac a) (mac 1) b (mac 2)) (mac 3) (also (mac 4))))").ToSyntax()
            .Replace("(mac a)", "a"));
    }

    // What a clause has beyond its parts is data, as it is for a form: it does not start again at the first.
    [Fact]
    public void WhatIsBeyondTheEndOfAClauseIsData()
    {
        var mine = new Evaluator.SpecialForm("(mine (also code))", "A test's form.")
        {
            Parts = [CoreFormParts.AnyClause("also", FormPart.Code("code"))],
            Evaluate = static (_, _) => Step.Value(NilValue.Instance)
        };
        using var evaluator = With(mine);
        evaluator.EvalAll("(defmacro mac (v & more) v)");

        Assert.Equal("(mine (also 1 (mac 2)))",
            evaluator.EvalAll("(macroexpand-all '(mine (also (mac 1) (mac 2))))").ToSyntax());
    }

    [Theory]
    [InlineData("(mine 1)")]
    [InlineData("(mine 1 :with 2)")]
    [InlineData("(mine (also 3) 1 (also 4) :with 2)")]
    public void AnOptionOrAClauseIsNotOneTooMany(string source)
    {
        using var evaluator = With(Evaluator.CheckedByParts(new("(mine thing [:with other] (also code)...)", "A test's form.")
        {
            Parts = [CoreFormParts.Value("thing"), CoreFormParts.Option(":with"), CoreFormParts.AnyClause("also", FormPart.Code("code"))],
            Evaluate = static (_, _) => Step.Value(new StringValue("ran"))
        }));
        Assert.Equal("\"ran\"", evaluator.EvalAll(source).ToSyntax());
    }

    // So that expanding code which calls no macro costs no copy of it, and keeps where it was written.
    [Theory]
    [InlineData("(let (a 1 b [a 2]) (if a `(x ,b) {:k (list b)}))")]
    [InlineData("(defclass C (:implements System.IDisposable (Dispose (this) (list 1))))")]
    public void CodeWithNothingToExpandIsGivenBackAsItWas(string source)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll($"(define code '{source})");
        Assert.Same(evaluator.EvalAll("code"), evaluator.EvalAll("(macroexpand-all code)"));
    }

    [Fact]
    public void PartsThatCannotBeToldApartAreRefused()
    {
        Assert.ThrowsAny<ArgumentException>(() => Mine() with
        {
            Parts = [new FormPart("first") { Optional = true }, new FormPart("second")]
        });
        Assert.ThrowsAny<ArgumentException>(() => Mine() with
        {
            Parts = [new FormPart("first") { Repeats = true }, new FormPart("second") { Repeats = true }]
        });
    }

    [Fact]
    public void AFormWithNoPartsCannotBeCheckedByThem() => Assert.Throws<ArgumentNullException>(() =>
        Evaluator.CheckedByParts(new Evaluator.SpecialForm("(mine x)", "A test's form.")));

    [Fact]
    public void ACopyWithoutPartsForgetsWhatTheySaid()
    {
        var copy = Positional() with { Parts = null };
        Assert.True(copy.Takes(0));
        Assert.True(copy.Takes(9));
        Assert.Empty(copy.Words);
        Assert.Equal(0, copy.FirstWord);
    }

    // An example shows the form, so has as many parts as the form takes.
    [Fact]
    public void EveryExampleFitsTheParts()
    {
        foreach (var name in Evaluator.SpecialForms)
        {
            var form = Evaluator.CoreForms.Find(name)!;
            if (form.Example is not { } example) continue;
            var written = (List)Parser.Parse(FormHelp.Alternatives(example)[0]);
            Assert.Equal(name, written.First.ToSyntax());
            Assert.True(form.Takes(written.Count - 1), example);
        }
    }

    // A form has one description, its descriptor; the other tables are for what is not a special form.
    [Fact]
    public void TheShapeTablesNameNoSpecialForm()
    {
        Assert.Empty(Evaluator.OtherShapeNames.Intersect(Evaluator.SpecialForms));
    }

    private static Evaluator.SpecialForm Positional() => Evaluator.CheckedByParts(new("(mine first then [else])", "A test's form.")
    {
        Parts =
        [
            new FormPart("first thing"),
            new FormPart("second") { Word = "then" },
            new FormPart("third") { Word = "else", Optional = true }
        ],
        Evaluate = static (_, _) => Step.Value(new StringValue("ran"))
    });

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

    // Only where the part itself would go is its word taken for a mistake.
    [Fact]
    public void APartsWordInAnEarlierPlaceIsAnOrdinaryName()
    {
        using var evaluator = new Evaluator();
        Assert.Equal("Unbound symbol: then (line 1, column 5)",
            Assert.Throws<EvalException>(() => evaluator.EvalAll("(if then 1 2)")).Message);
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
