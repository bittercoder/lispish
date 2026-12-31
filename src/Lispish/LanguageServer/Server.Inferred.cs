namespace Lispish.LanguageServer;

// What is worked out of code that is asked about, rather than checked: a result in another file, and what an editor or a
// REPL asks the type of.
internal sealed partial class Server
{
    // A question put to the types of a file once its names are bound, and its answer.
    private sealed class Probe(Func<Inference, SourceLists, Inferred?> ask)
    {
        public Func<Inference, SourceLists, Inferred?> Ask { get; } = ask;

        public Inferred? Found { get; set; }
    }

    // The functions whose results are being worked out across files, so that those in terms of each other end.
    private readonly HashSet<(string Uri, string Name)> _across = [];

    // The last expression of the one function by a name that declares no result, where its body is what it gives.
    private static SExprBase? Body(FileInfo file, SourceLists lists, string name)
    {
        var definitions = file.Definitions.Where(d => d.Name == name && d.SymbolKind != 6).Take(2).ToList();
        if (definitions is not [{ Broken: false } definition] || lists.At(definition.Start) is not { } form
            || form.First is not Symbol head)
            return null;
        var word = Evaluator.Unprefixed(head.Name);
        if (!DefinitionHeads.IsDefn(word) || DefinitionHeads.IsAsync(word)) return null;
        form = MetaClause.TakeDef(form).Left;
        var parameters = DefnLayout.ParametersAt(form);
        return form.Count > parameters + 1 && form[1] is Symbol written && GenericName.Split(written.Name).Variables.Count == 0
               && !form.Any(part => part is KeywordValue { Name: "returns" })
            ? form.Last()
            : null;
    }

    private Inferred? ResultElsewhere(FileInfo file, string name)
    {
        if (!_across.Add((file.Uri, name))) return null;
        var found = Ask(file, file.Text,
            (inference, lists) => Body(file, lists, name) is { } body ? inference.TypeOf(body) : null);
        _across.Remove((file.Uri, name));
        // A place in another file cannot be shown beside this one.
        return found is null ? null : found with { At = default };
    }

    // Reads a file as a check of its types does, and puts a question to what it has read.
    private Inferred? Ask(FileInfo file, string text, Func<Inference, SourceLists, Inferred?> question)
    {
        if (Diagnostics.Of(text).Count > 0 || ResolverOf(file.Uri, text) is not { } resolver) return null;
        var syntax = Syntax.Of(text);
        var uses = resolver.Uses.ToList();
        var byStart = uses.Where(u => u.Kind == UseKind.Code).GroupBy(u => u.Range.Start).ToDictionary(g => g.Key, g => g.First());
        var names = NamesOf(file, text, syntax, uses, ExpandMacros(file, text, syntax, resolver));
        var opaque = Remembered(name => IsOpaque(file, name));
        var probe = new Probe(question);
        WrongTypes(file, text, new SourceLists(text), syntax, byStart, resolver,
            Unjudged(file, text, syntax, byStart, names, opaque), names, [], [], [], probe);
        return probe.Found;
    }
}
