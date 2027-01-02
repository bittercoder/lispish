using Lispish.LanguageServer;

namespace Lispish;

// The name and parameters of a function or macro, as the text of its definition writes them.
internal static class TextDefinition
{
    // The first Skip children of Parameters are not parameters: (define (name a) ...) starts them with the name.
    public readonly record struct Found(Node Name, Node Parameters, int Skip);

    public static Found? Of(string text, Node form)
    {
        if (form.Children is not [{ Kind: NodeKind.Atom } head, var second, ..]) return null;
        second = DefName(text, Word(text, head), second);
        if (second.Kind == NodeKind.Atom) second = GenericName.Bare(text, second);
        // (def name (:meta ...) value), where the value is last.
        var value = form.Children.Count > 3 && form.Children[2].Children is [var said, ..] && Word(text, said) == ":meta" ? 3 : 2;
        switch (Word(text, head))
        {
            case var word when DefinitionHeads.IsDefine(word) && word != "def" && second.Kind == NodeKind.List:
                return second.Children is [{ Kind: NodeKind.Atom } named, ..] ? new Found(named, second, 1) : null;
            case var word when DefinitionHeads.IsDefine(word) && second.Kind == NodeKind.Atom:
                return form.Children.Count > value && FunctionParameters(text, form.Children[value]) is { } written
                    ? new Found(second, written, 0)
                    : null;
            case var word when DefinitionHeads.IsDefn(word) && second.Kind == NodeKind.Atom:
                var at = form.Children.Count > 3 && form.Children[2].Kind == NodeKind.String ? 3 : 2;
                if (form.Children.Count > at + 1 && form.Children[at].Children is [var clause, ..] && Word(text, clause) == ":meta")
                    at++;
                return form.Children.Count > at && form.Children[at].IsSequence
                    ? new Found(second, form.Children[at], 0)
                    : null;
            case "defserver" when second.Kind == NodeKind.Atom:
                // What a process is started with is what init takes.
                return form.Children.Skip(2).Select(clause => clause.Children)
                    .FirstOrDefault(c => c is [var first, { IsSequence: true }, ..] && Word(text, first) == "init") is { } init
                    ? new Found(second, init[1], 0)
                    : null;
            case "defmacro" or "defpattern" or "defrecord" or "defgeneric" when second.Kind == NodeKind.Atom:
                var bound = form.Children.Skip(2)
                    .FirstOrDefault(c => c.Kind != NodeKind.String && (c.Children is not [var first, ..] || Word(text, first) != ":meta"));
                return bound is { IsSequence: true }
                    ? new Found(second, bound, 0)
                    : null;
            default:
                return null;
        }
    }

    // What makes a case of a union, as (Card (digits :type String)) in a defunion writes it.
    public static Found? Case(string text, Node form, string name) =>
        form.Children is [{ Kind: NodeKind.Atom } head, _, ..] && Word(text, head) == "defunion"
        && form.Children.Skip(2).FirstOrDefault(c => c.Children is [{ Kind: NodeKind.Atom } named, ..] && Word(text, named) == name)
            is { } written
            ? new Found(written.Children[0], written, 1)
            : null;

    // A defn without its doc or body, as (defn area [width] :returns Integer. Its bracket is left open.
    public static string? Header(string text, Node form)
    {
        if (form.Children is not [{ Kind: NodeKind.Atom } head, ..]
            || !DefinitionHeads.IsDefn(Evaluator.Unprefixed(Word(text, head)))
            || Of(text, form) is not { Parameters.Closed: true } found)
            return null;
        var parameters = found.Parameters.TextIn(text);
        if (parameters.Contains('\n'))
            parameters = $"[{string.Join(' ', found.Parameters.Children.Select(p => p.TextIn(text)))}]";
        var returns = Returns(text, found.Parameters) is { } type
            ? $" :returns {string.Join(' ', type.TextIn(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}"
            : "";
        // The name as written, which has the type variables of a generic function.
        return $"({head.TextIn(text)} {form.Children[1].TextIn(text)} {parameters}{returns}";
    }

    // The T of the ":returns T" that follows the parameters of a definition or a fn, or null. A doc may come first.
    public static Node? Returns(string text, Node parameters)
    {
        if (parameters.Parent is not { } form) return null;
        var at = form.Children.IndexOf(parameters) + 1;
        if (at < form.Children.Count && form.Children[at].Kind == NodeKind.String) at++;
        return at + 1 < form.Children.Count && Word(text, form.Children[at]) == ":returns" ? form.Children[at + 1] : null;
    }

    // The name in (def (name :type T) value), which is no signature; anything else as it is.
    public static Node DefName(string text, string head, Node target) =>
        Evaluator.Unprefixed(head) == "def"
        && target is { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } name, var keyword, ..] }
        && Word(text, keyword) == ":type"
            ? name
            : target;

    // How a call of a read definition by defmacro, defn or define is written, for a module whose text the reader of it
    // cannot see.
    public static string Signature(List form, string head, string name)
    {
        var macro = head == "defmacro";
        if (head == "defunion"
            && form.Rest.OfType<List>().FirstOrDefault(c => c is { IsEmpty: false, First: Symbol first } && first.Name == name[(name.LastIndexOf('/') + 1)..]) is { } made)
            return $"({string.Join(' ', TypeDefs.SplitCase(made).Fields.Where(f => !MetaClause.IsClause(f)).Select(f => f.ToSyntax()).Prepend(name))})";
        var (parameters, types) = Split(Parameters(form, head));
        // A list among a macro's parameters takes an argument apart, and among a function's is a name with its default.
        var written = (macro ? parameters : OptionNotes.Without(parameters))
            .Select((p, i) =>
            {
                string Shown(SExprBase part) => macro ? BindingList.SuggestedPattern(part) : BindingList.Deep(part).ToSyntax();
                if (types?[i] is not { } type) return Shown(p);
                return !macro && p is List { Count: 2 } pair
                    ? TypeSyntax.Annotate(Shown(pair.First), Shown(pair.Rest.First), type.ToSyntax())
                    : TypeSyntax.Annotate(Shown(p), null, type.ToSyntax());
            });
        return macro && Evaluator.WrittenSignatures.TryGetValue(name, out var told) ? told
            : $"({string.Join(' ', written.Prepend(name))})";
    }

    private static (IEnumerable<SExprBase> Parameters, SExprBase?[]? Types) Split(IEnumerable<SExprBase> parameters) =>
        Evaluator.SplitTypes(parameters as List ?? BindingList.Build([.. parameters], default));

    internal static IEnumerable<SExprBase> Parameters(List form, string head) =>
        (head == "defmacro" ? BindingList.Items(MetaClause.Take(form, 2).Left[2])
            : DefinitionHeads.IsDefn(head) ? BindingList.Items(form[DefnLayout.ParametersAt(form)])
            : TypeSyntax.IsTypedDef(head, form[1]) ? List.Empty
            : (form[1] as List)?.Rest) ?? List.Empty;

    // The doc string of a read definition: (define (name a) doc body...), (defn name doc [a] body...) or
    // (defmacro name [a] doc body...).
    public static string? Doc(List form) => WrittenDoc(form) ?? MetaDoc(form);

    // What (:meta (doc "...")) says, where there is no doc string.
    private static string? MetaDoc(List form) =>
        form is { Count: > 3, First: Symbol head } && Evaluator.MetaTargetOf(Evaluator.Unprefixed(head.Name)) is "function" or "value" or "macro"
            ? form.Skip(2).Take(2).Where(MetaClause.IsClause).SelectMany(clause => ((List)clause).Rest).OfType<List>()
                .Select(entry => entry is { Count: 2, First: Symbol { Name: "doc" } } && entry[1] is StringValue said ? said.Value : null)
                .FirstOrDefault(said => said is not null)
            : null;

    private static string? WrittenDoc(List form)
    {
        if (form is not { Count: > 3, First: Symbol head }) return null;
        if (Evaluator.Unprefixed(head.Name) == "defmacro") form = MetaClause.Take(form, 2).Left;
        if (form.Count <= 3) return null;
        var word = Evaluator.Unprefixed(head.Name);
        if (DefinitionHeads.IsDefn(word)) return OptionNotes.AddTo(DefnLayout.Doc(form), Split(Parameters(form, word)), Parameters(form, word));
        var at = word == "defmacro" ? 3 : DefinitionHeads.IsDefine(word) && form[1] is List ? 2 : 0;
        if (at == 0) return null;
        at = DefnLayout.AfterReturns(form, at);
        var written = form.Count > at + 1 && form[at] is StringValue doc ? doc.Value : null;
        // A list among a macro's parameters takes an argument apart, so it describes nothing.
        return word == "defmacro" ? written : OptionNotes.AddTo(written, Split(Parameters(form, word)), Parameters(form, word));
    }

    // The parameter list of (lambda (a) ...), (fn [a] ...) and their async forms, or null.
    public static Node? FunctionParameters(string text, Node function) =>
        function.Children is [{ Kind: NodeKind.Atom } head, { IsSequence: true } parameters, ..]
        && Word(text, head) is var word && (word == "=>" || DefinitionHeads.IsLambda(word))
            ? parameters
            : null;

    private static string Word(string text, Node node) => Evaluator.Unprefixed(text[node.Start..node.End]);
}
