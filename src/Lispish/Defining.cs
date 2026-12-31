namespace Lispish;

/// <summary>
/// What a form defines by name. define goes by its shape, and defpattern and defunion are macros, so those are told by
/// their heads; any other form says it in its parts, with <see cref="FormPart.Defines"/>.
/// </summary>
internal static class Defining
{
    private static DefinitionKind? ByHead(string head, bool makesFunction) => head switch
    {
        _ when DefinitionHeads.IsDefn(head) => DefinitionKind.Function,
        _ when DefinitionHeads.IsDefine(head) => makesFunction ? DefinitionKind.Function : DefinitionKind.Value,
        "defpattern" => DefinitionKind.Generic,
        "defunion" => DefinitionKind.Interface,
        _ => null
    };

    private static bool IsLambda(string head) => DefinitionHeads.IsLambda(Evaluator.Unprefixed(head));

    /// <summary>What a parsed form defines. A name may be something else, where the form is written wrongly.</summary>
    public static IReadOnlyList<(SExprBase Name, DefinitionKind Kind)> In(List form, FormsInText forms)
    {
        if (form is not { Count: >= 2, First: Symbol { Package: null } head }) return [];
        if (Evaluator.Is(head, "import"))
            return [.. TypeAliases.In(form).Select(a => ((SExprBase)a.Name, DefinitionKind.TypeAlias))];
        var second = form.ElementAt(1);
        if (TypeSyntax.IsTypedDef(head.Name, second)) second = ((List)second).First;
        var makesFunction = second is List
            || form.Count > 2 && form.ElementAt(2) is List { IsEmpty: false, First: Symbol lambda } && IsLambda(lambda.Name);
        if (ByHead(Evaluator.Unprefixed(head.Name), makesFunction) is { } kind)
            {
            var target = second is List { Count: > 0 } list ? list.First : second;
            return [(target is Symbol generic ? GenericName.Bare(generic) : target, kind)];
        }
        if (forms.Find(head.Name)?.Described is not { } shape) return [];
        var found = new List<(SExprBase, DefinitionKind)>();
        Gather(form.Rest, PartMatcher.ForForm(shape.PartsFor(second is List)), found);
        return found;
    }

    private static void Gather(IEnumerable<SExprBase> items, PartMatcher matcher, List<(SExprBase, DefinitionKind)> found)
    {
        foreach (var item in items)
        {
            var part = matcher.Next(item);
            if (part.Defined is { } defined) found.Add((item, defined));
            else if (BindingList.Group(part, item) is { } list)
            {
                var (inner, from) = PartMatcher.ForGroup(part);
                Gather(list.Skip(from), inner, found);
            }
        }
    }

    /// <summary>The same, for a form of text that may not parse. Each name is an atom.</summary>
    public static IReadOnlyList<(Node Name, DefinitionKind Kind)> In(string text, Node form, FormsInText forms)
    {
        if (form is not { Head: { } head, Children: [_, var second, ..] }) return [];
        string Word(Node node) => text[node.Start..node.End];
        second = TextDefinition.DefName(text, Word(head), second);
        if (Evaluator.Unprefixed(Word(head)) == "import")
            return [.. TypeAliases.In(text, form).Select(a => (a.Name, DefinitionKind.TypeAlias))];
        var makesFunction = second.Kind == NodeKind.List
            || form.Children is [_, _, { Head: { } lambda }, ..]
            && IsLambda(Word(lambda));
        if (ByHead(Evaluator.Unprefixed(Word(head)), makesFunction) is { } kind)
        {
            var named = second.Kind == NodeKind.List ? second.Children.FirstOrDefault() : second;
            return named is { Kind: NodeKind.Atom } ? [(GenericName.Bare(text, named), kind)] : [];
        }

        if (forms.Find(Word(head))?.Described is not { } shape) return [];
        var found = new List<(Node, DefinitionKind)>();
        Gather(text, form.Children.Skip(1), PartMatcher.ForForm(shape.PartsFor(second.Kind == NodeKind.List)), found);
        return found;
    }

    private static void Gather(string text, IEnumerable<Node> items, PartMatcher matcher, List<(Node, DefinitionKind)> found)
    {
        foreach (var item in items)
        {
            var part = matcher.NextOf(text, item);
            if (part.Defined is { } defined)
            {
                if (item.Kind == NodeKind.Atom) found.Add((item, defined));
            }
            else if (part.Parts is not null && item.IsSequence)
            {
                var (inner, from) = PartMatcher.ForGroup(part);
                Gather(text, item.Children.Skip(from), inner, found);
            }
        }
    }

    /// <summary>
    /// The names that a text defines at its top level with the language's forms, which is what says that a name is the
    /// program's own.
    /// </summary>
    public static HashSet<string> Names(string text, Syntax syntax)
    {
        var forms = new FormsInText(Evaluator.CoreForms, static () => []);
        var names = new HashSet<string>();
        foreach (var form in syntax.Top)
        {
            foreach (var (name, _) in In(text, form, forms))
                names.Add(text[name.Start..name.End]);
            // Parsed a form at a time, as the rest of the text may not parse.
            if (text.AsSpan(form.Start, form.End - form.Start).Contains(":refer", StringComparison.Ordinal))
                foreach (var parsed in HalfWritten.Forms(text, form.Start, form.End) ?? []) AddReferred(parsed, names);
        }

        return names;
    }

    /// <summary>The same, of a text that has been parsed.</summary>
    public static HashSet<string> Names(IReadOnlyList<SExprBase> parsed)
    {
        var forms = new FormsInText(Evaluator.CoreForms, static () => []);
        var names = new HashSet<string>();
        foreach (var form in parsed)
            if (form is List list)
            {
                foreach (var (written, _) in In(list, forms))
                    if (written is Symbol name)
                        names.Add(name.Name);
                AddReferred(list, names);
            }

        return names;
    }

    // What a require brings in by name, as it is called here.
    private static void AddReferred(SExprBase form, HashSet<string> names)
    {
        if (form is not List list) return;
        var requires = new System.Collections.Generic.List<LanguageServer.RequireInfo>();
        LanguageServer.Workspace.CollectRequires(list, requires);
        foreach (var require in requires)
            names.UnionWith(require.Refer.Select(r => r.Local));
    }
}
