namespace Lispish;

/// <summary>
/// The names that a form binds for what is written inside it: parameters, let names, loop variables and the like. They are
/// found from the shape of the text alone, so they are known while the text is being typed and does not yet parse.
/// </summary>
internal static class CompletionScope
{
    /// <summary>
    /// The special forms and macros that name what the forms inside them can see, which <see cref="Locals"/> looks for. A test
    /// asks of each special form that it is here, or is said to bind nothing, so that a new one has to be thought about.
    /// </summary>
    public static readonly IReadOnlySet<string> BindingForms = new HashSet<string>
    {
        "lambda", "async-lambda", "=>", "define", "define-async", "defmacro", "defpattern", "defmethod", "let", "using",
        "if-let", "when-let", "doseq", "dotimes", "try", "defclass", "definterface", "reify", "extend",
    };

    /// <summary>The lists that the cursor is inside, outermost first.</summary>
    public static List<Node> Around(Syntax syntax, int cursor)
    {
        var chain = new List<Node>();
        var level = syntax.Top;
        while (level.FirstOrDefault(n => n.Kind == NodeKind.List && n.Start < cursor && (cursor < n.End || !n.Closed && cursor <= n.End)) is { } list)
        {
            chain.Add(list);
            level = list.Children;
        }

        return chain;
    }

    /// <summary>The names that can be seen at the cursor from the forms around it, innermost first, each with how it came to be bound.</summary>
    public static IReadOnlyList<(string Name, string Detail)> Locals(string text, int cursor, int typing)
    {
        var chain = Around(Syntax.Of(text), cursor);
        var found = new List<(string, string)>();
        string Word(Node node) => text[node.Start..Math.Min(node.End, text.Length)];

        void Add(Node name, string detail, bool hoisted = false)
        {
            if (name.Kind != NodeKind.Atom || name.Start == typing || name.End > cursor && !hoisted) return;
            var word = Word(name);
            if (word.Length > 0 && word[0] is not (':' or '&' or '#' or '\'' or '"') && !char.IsAsciiDigit(word[0])) found.Add((word, detail));
        }

        // A name, or the names of a pattern that takes something apart.
        void AddAll(Node pattern, string detail)
        {
            if (pattern.Kind == NodeKind.List) foreach (var inner in pattern.Children) AddAll(inner, detail);
            else Add(pattern, detail);
        }

        void Parameters(Node? parameters, string detail, int skip = 0)
        {
            if (parameters is not { Kind: NodeKind.List } || cursor < parameters.End && parameters.Closed || cursor <= parameters.End && !parameters.Closed) return;
            foreach (var parameter in parameters.Children.Skip(skip))
                if (parameter.Kind == NodeKind.List) { if (parameter.Children.Count > 0) Add(parameter.Children[0], detail); }
                else Add(parameter, detail);
        }

        for (var depth = chain.Count - 1; depth >= 0; depth--)
        {
            var form = chain[depth];
            var children = form.Children;
            if (children.Count == 0 || children[0].Kind != NodeKind.Atom) continue;
            var head = Word(children[0]);
            var at = (int index) => index < children.Count ? children[index] : null;

            // The defines of a body can be used throughout it.
            foreach (var child in children.Skip(1))
                    if (child.Kind == NodeKind.List && child.Children is [{ Kind: NodeKind.Atom } definer, var named, ..]
                        && Word(definer) is "define" or "define-async")
                        Add(named.Kind == NodeKind.List ? named.Children.FirstOrDefault() ?? named : named, "defined in the form around", hoisted: true);

            // The members of a class, an interface or an object, and the methods that a protocol is extended with.
            var parent = depth > 0 ? chain[depth - 1] : null;
            var parentHead = parent?.Children is [{ Kind: NodeKind.Atom } ph, ..] ? Word(ph) : null;
            if (FormHelp.MemberForm(text, form)?.Head is { } member)
            {
                if (member is "method" or "static") Parameters(at(2), "parameter");
                else if (member == "constructor") Parameters(at(1), "parameter");
            }
            else if (parentHead is "property" or "event" or ":implements" or ":extends" or "definterface" or "extend")
                Parameters(at(1), "parameter");

            switch (head)
            {
                case "lambda" or "async-lambda" or "=>":
                    Parameters(at(1), "parameter");
                    break;
                case "define" or "define-async" when at(1) is { Kind: NodeKind.List } signature:
                    Parameters(signature, "parameter", skip: 1);
                    break;
                case "defmacro" or "defpattern" or "defmethod":
                    Parameters(at(2), "parameter");
                    break;
                case "let" or "using" when at(1) is { Kind: NodeKind.List } bindings:
                    for (var i = 0; i + 1 < bindings.Children.Count; i += 2)
                        if (bindings.Children[i + 1].End <= cursor && (bindings.Children[i + 1].Closed || bindings.Children[i + 1].Kind != NodeKind.List))
                            AddAll(bindings.Children[i], "let name");
                    break;
                case "if-let" or "when-let" or "doseq" or "dotimes" when at(1) is { Kind: NodeKind.List, Children: [var name, var value, ..] } pair:
                    if (value.End <= cursor && (value.Closed || value.Kind != NodeKind.List)) AddAll(name, head is "doseq" or "dotimes" ? "loop variable" : "bound name");
                    break;
                case "catch" when at(2) is { } caught:
                    Add(caught, "caught error");
                    break;
            }
        }

        return found;
    }
}
