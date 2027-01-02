namespace Lispish.LanguageServer;

// What is worked out of code that is asked about, rather than checked: a result in another file, and what an editor or a
// REPL asks the type of.
internal sealed partial class Server
{
    // Whether what a function of the library says it returns is taken, though it was never checked.
    public bool LibraryClaims { get; init; } = true;

    // What a function of the session's that declares no result gives, as read from how it was written.
    public Inferred? ResultOfClosure(string name, ClosureValue closure)
    {
        if (closure.IsAsync || closure.Returns is not null || closure.Body.Length == 0 || !_across.Add(("session", name)))
            return null;
        var text = $"(defn {name} [{string.Join(' ', closure.Written())}]\n{string.Join('\n', closure.Body.Select(b => b.ToSyntax()))})";
        const string uri = "file:///session.lsp";
        _workspace.SetOpen(uri, text);
        var found = _workspace.Find(uri) is { } file
            ? Ask(file, text, (context, lists) =>
            {
                if (Body(file, lists, name) is not { } body) return null;
                context.Entering(name, body);
                return context.TypeOf(body);
            })
            : null;
        _across.Remove(("session", name));
        return found is null ? null : found with { At = default };
    }

    // How what a function of a text gives is shown, where it declares nothing. The text may be half written.
    public string? ResultWorked(string uri, string text, string name)
    {
        using var lent = _workspace.Lend(uri, HalfWritten.Of(text).Readable);
        return _workspace.Find(uri) is { } file ? Shown(ResultElsewhere(file, name)) : null;
    }

    public string? ResultShown(string name, ClosureValue closure) => Shown(ResultOfClosure(name, closure));

    private static string? Shown(Inferred? found) =>
        found is null || found.Type.IsUnknown || found.Type.Equals(TypeExpr.Any) || found.Type is NamedType { Name: "Nothing" }
            ? null
            : Unify.Show(SumTypes.Widened(found.Type));

    private Inferred? ResultInSession(string name) =>
        // What a closure has of its own cannot be read from its text.
        Session is not null && Evaluator.ValueWithoutRunning(name, Session) is ClosureValue closure
        && (ReferenceEquals(closure.Environment, Session) || closure.Environment.Parent is null)
        && Evaluator.LibraryNameOf(name, closure) is null
            ? ResultOfClosure(name, closure)
            : null;

    // What the type of code is, where the text is one that no client has open. The foreign part answers what is not
    // Lispish's to say, given the text and what each local by a name was last bound to.
    public Inferred? TypeAt(string text, int offset,
        Func<SExprBase, string, Inference, Func<string, Inferred?>, Inferred?>? foreign = null) =>
        AskAt(text, offset, foreign, (inference, code) => inference.TypeOf(code));

    // The type of each item of the (do ...) written at an offset, from one reading of the text; none if it cannot be
    // read. The foreign part is asked only of an item that Lispish has no type for, as it loses types such as Integer.
    public IReadOnlyList<TypeExpr?> TypesAt(string text, int offset,
        Func<SExprBase, string, Inference, Func<string, Inferred?>, Inferred?> foreign)
    {
        IReadOnlyList<TypeExpr?> types = [];
        AskAt(text, offset, foreign, (inference, code) =>
        {
            if (code is not List list) return null;
            var asked = inference.Foreign;
            types = [.. list.Rest.Select(item =>
            {
                inference.Foreign = null;
                var own = inference.TypeOf(item)?.Type;
                if (own is { IsUnknown: false }) return own;
                inference.Foreign = asked;
                return inference.TypeOf(item)?.Type ?? own;
            })];
            return null;
        });
        return types;
    }

    private Inferred? AskAt(string text, int offset,
        Func<SExprBase, string, Inference, Func<string, Inferred?>, Inferred?>? foreign,
        Func<Inference, SExprBase, Inferred?> question)
    {
        const string uri = "file:///asked.lsp";
        // A form elsewhere that does not parse is left out, with everything else where it was.
        text = HalfWritten.Of(text).Readable;
        _workspace.SetOpen(uri, text);
        if (_workspace.Find(uri) is not { } file || ResolverOf(uri, text) is not { } resolver) return null;
        var declarations = resolver.Uses.Where(u => u.IsDeclaration && u.Range.Start < offset).ToList();
        var index = new TextIndex(text);
        var syntax = Syntax.Of(text);
        return Ask(file, text, (context, lists) =>
        {
            var inference = context.Inference;
            if (foreign is not null)
                inference.Foreign = code => foreign(code, text, inference, name =>
                {
                    var at = code.Position.IsKnown ? index.Offset(code.Position) : offset;
                    var seen = declarations.LastOrDefault(d => d.Name == name && d.Range.Start < at && Sees(syntax, text, d.Range.Start, at));
                    if (seen.Name is null) return null;
                    // Found, though nothing may be known of it, so that no other by the name is taken for it.
                    if (inference.OfBinding(seen.Range.Start) is { } bound) return bound;
                    // What is declared of it, asked without this, which would otherwise ask of itself.
                    var asked = inference.Foreign;
                    inference.Foreign = null;
                    var said = Written(lists.Forms, seen.Range.Start, index) is { } declared ? inference.TypeOf(declared) : null;
                    inference.Foreign = asked;
                    return said ?? new(TypeExpr.Any);
                });
            if (Written(lists.Forms, offset, index) is not { } code) return null;
            context.Need(code);
            return question(inference, code);
        });
    }

    // The forms whose names are seen only within them.
    private static readonly HashSet<string> Scoping = new(StringComparer.Ordinal)
    {
        "let", "fn", "fn-async", "lambda", "=>", "defn", "defn-async", "defmacro", "for", "doseq", "dotimes", "loop",
        "if-let", "when-let", "match", "try", "using"
    };

    // Whether the name declared at one place can be written at another: whether the form that binds it holds both. A name
    // that no such form binds is the whole text's.
    private static bool Sees(Syntax syntax, string text, int declaration, int at)
    {
        var binding = CompletionScope.Around(syntax, declaration).LastOrDefault(n =>
            n is { Kind: NodeKind.List, Head: { } head } && Scoping.Contains(Evaluator.Unprefixed(text[head.Start..head.End])));
        return binding is null || binding.Start <= at && at <= binding.End;
    }

    // The outermost code that is written at an offset.
    private static SExprBase? Written(IEnumerable<SExprBase> forms, int offset, TextIndex index)
    {
        foreach (var code in forms)
        {
            if (code is Symbol or List && code.Position.IsKnown && index.Offset(code.Position) == offset) return code;
            var within = code switch
            {
                List list => Written(list, offset, index),
                VectorValue vector => Written(vector.Items, offset, index),
                SetValue set => Written(set.Items, offset, index),
                MapValue map => Written(map.Items.SelectMany(e => new[] { e.Key, e.Value }), offset, index),
                _ => null
            };
            if (within is not null) return within;
        }

        return null;
    }

    // The functions whose results are being worked out across files, so that those in terms of each other end.
    private readonly HashSet<(string Uri, string Name)> _across = [];

    // The last expression of the one function by a name that declares no result, where its body is what it gives.
    private static SExprBase? Body(FileInfo file, SourceLists lists, string name) =>
        Body(file.Named(name).Where(d => d.SymbolKind != 6), lists);

    private static SExprBase? Body(IEnumerable<Definition> definitions, SourceLists lists)
    {
        if (definitions.Take(2).ToList() is not [{ Broken: false } definition] || lists.At(definition.Start) is not { } form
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
            (context, lists) =>
            {
                if (Body(file, lists, name) is not { } body) return null;
                context.Entering(name, body);
                return context.TypeOf(body);
            });
        _across.Remove((file.Uri, name));
        // A place in another file cannot be shown beside this one.
        return found is null ? null : found with { At = default };
    }

    // Reads a file as a check of its types does, and puts a question to what it has read.
    private Inferred? Ask(FileInfo file, string text, Func<CheckContext, SourceLists, Inferred?> question)
    {
        if (Diagnostics.Of(text).Count > 0 || ResolverOf(file.Uri, text) is not { } resolver) return null;
        var syntax = Syntax.Of(text);
        var uses = resolver.Uses.ToList();
        var byStart = uses.Where(u => u.Kind == UseKind.Code).GroupBy(u => u.Range.Start).ToDictionary(g => g.Key, g => g.First());
        var names = NamesOf(file, text, syntax, uses, ExpandMacros(file, text, syntax, resolver));
        var opaque = Remembered(name => IsOpaque(file, name));
        return WrongTypes(file, text, new SourceLists(text), syntax, byStart, resolver,
            Unjudged(file, text, syntax, byStart, names, opaque), names, [], [], [], question);
    }
}
