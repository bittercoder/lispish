namespace Lispish.LanguageServer;

// The values that declared types refuse, as far as that can be told from the text: a literal, a name of a declared type,
// and a name of no type. Where which function is called is not certain, nothing is said.
internal sealed partial class Server
{
    /// <summary>The scope of a session whose definitions the text may use, as (check ...) at a REPL asks of.</summary>
    private Environment? Session { get; init; }

    // Told of each Judgement that a check makes.
    public Action<Judgement>? OnJudged { get; set; }

    // With a question, nothing is judged: it is put to what was read, and its answer given.
    private Inferred? WrongTypes(FileInfo file, string text, SourceLists lists, Syntax syntax,
        Dictionary<int, SymbolResolver.Use> byStart, SymbolResolver resolver, Spans opaque, ProgramNames names,
        List<Finding> findings, HashSet<(TextRange, string, string)> seen, Dictionary<int, TypeExpr> worked,
        Func<CheckContext, SourceLists, Inferred?>? question = null)
    {
        // A question is of the types alone, whatever mode its file is in.
        var policy = question is null && SeverityOf("strict", Error) > 0 && IsStrict(file, text, lists)
            ? Policy.Strict
            : Policy.Loose;
        var context = new CheckContext(this, file, text, lists, syntax, byStart, resolver, opaque, names, findings, seen,
            new Judgements(policy, OnJudged));
        context.Read(asking: question is not null);
        if (question is not null) return question(context, lists);

        context.Prepare();
        // What is found is listed in the order that these find it.
        CheckRule[] rules =
        [
            new ExpectedTypesRule(context), new NamedTypesRule(context), new ConditionsRule(context), new CallsRule(context), new MembersRule(context), new AssignmentsRule(context),
            new ResultsRule(context), new ShapesRule(context), new WrittenTypesRule(context), new WorkedTypesRule(context),
            new LanguageClauseRule(context), new UnknownsRule(context), new MatchesRule(context)
        ];
        foreach (var rule in rules) rule.Run();

        context.NoteWorked(worked);
        return null;
    }

    // The calls that a threading form's steps make, each with what the steps before it give, or null for the first.
    private static IEnumerable<(SExprBase Head, List Call, SExprBase? Threaded)> Steps(List form, bool last)
    {
        var parts = form.ToArray();
        var value = parts[1];
        foreach (var step in parts.Skip(2))
        {
            var items = step is List { IsEmpty: false } written ? written.ToArray() : [step];
            SExprBase[] made = last ? [.. items, value] : [items[0], value, .. items[1..]];
            var call = BindingList.Build(made, step.Position);
            yield return (items[0], call, value == parts[1] ? null : value);
            value = call;
        }
    }

    // The calls that the steps of a ->, ->> or doto make. Every step of a doto is given what it starts with.
    private static IEnumerable<List> ThreadedCalls(List form)
    {
        if (form.First is not Symbol { Name: "doto" }) return Steps(form, last: ((Symbol)form.First).Name == "->>").Select(s => s.Call);
        var value = form[1];
        return form.Skip(2).Select(step =>
        {
            var items = step is List { IsEmpty: false } written ? written.ToArray() : [step];
            return BindingList.Build([items[0], value, .. items[1..]], step.Position);
        });
    }

    // The forms that bind or test a value.
    private static readonly HashSet<string> ReadsAValue =
        new(StringComparer.Ordinal) { "def", "let", "if", "when", "unless", "while", "not", "and", "or", "cond", "for", "doseq" };

    // The T of the ":returns T" that a definition's body starts with, perhaps after its doc.
    private static SExprBase? ResultIn(string word, List form)
    {
        var body = word == "defmacro" ? 3 : DefinitionHeads.IsDefn(word) ? DefnLayout.ParametersAt(form) + 1 : 2;
        // (def name (fn [a] :returns T a))
        if (DefinitionHeads.IsDefine(word) && form is { Count: 3 } && form[2] is List made && form[1] is Symbol)
            (form, body) = (made, 2);
        if (form.Count > body + 1 && form[body] is StringValue) body++;
        return DefnLayout.AfterReturns(form, body) > body ? form[body + 1] : null;
    }
}
