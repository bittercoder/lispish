namespace Lispish;

/// <summary>
/// The names that a form binds for what is written inside it: parameters, let names, loop variables and the like. They are
/// found from the shape of the text alone, so they are known while the text is being typed and does not yet parse.
/// </summary>
internal static class CompletionScope
{
    /// <summary>
    /// The macros, and the special forms whose names are not all said by their parts, that <see cref="Locals"/> looks for by
    /// name. Any other form that binds names is walked by its parts.
    /// </summary>
    public static readonly IReadOnlySet<string> BindingForms = new HashSet<string>
    {
        "=>", "define", "define-async", "defpattern", "defmethod", "if-let", "when-let", "doseq", "dotimes", "defclass",
        "definterface", "reify", "extend",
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

    /// <summary>Whether the text defines a name at its top level, which is then what the name means.</summary>
    public static bool DefinedInText(string text, string name) =>
        Syntax.Of(text).Top.Any(n => n is { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } head, { } second, ..] }
            && text[head.Start..head.End] is "define" or "define-async" or "defmacro"
            && (second.Kind == NodeKind.List ? second.Children.FirstOrDefault() : second) is { Kind: NodeKind.Atom } defined
            && text[defined.Start..defined.End] == name);

    /// <summary>The names that can be seen at the cursor from the forms around it, innermost first, each with how it came to be bound.</summary>
    public static IReadOnlyList<(string Name, string Detail)> Locals(
        string text, int cursor, int typing, FormRegistry forms)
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

        // What a form walked by its parts has bound by the time it comes to what is at the cursor.
        void ByParts(Node form, Evaluator.SpecialForm special)
        {
            var bound = new List<(Node Name, string Detail)>();
            var parts = form.Children.Count > 1 && form.Children[1].Kind == NodeKind.List && special.SignatureParts is { } signature
                ? signature
                : special.Parts;
            Items(form, 1, PartMatcher.ForForm(parts), bound);
        }

        // Matches the items of a list, gathering what they bind, up to the one the cursor is in or before. That one sees
        // what has been gathered, unless it is a value, which is evaluated before the form.
        void Items(Node list, int from, PartMatcher matcher, List<(Node Name, string Detail)> bound)
        {
            Node? waiting = null; // a name that the next item does not see
            var waitingAs = "";
            foreach (var item in list.Children.Skip(from))
            {
                if (item.Start >= cursor) break;
                var atCursor = item.Kind == NodeKind.List
                    ? cursor < item.End || !item.Closed && cursor <= item.End
                    : item.Start == typing && cursor <= item.End;
                var part = Next(ref matcher, item);
                if (atCursor)
                {
                    Within(item, part, matcher, bound);
                    return;
                }

                if (part.BoundAfterNext)
                {
                    (waiting, waitingAs) = (item, part.BoundAs ?? "bound name");
                    continue;
                }

                Bound(item, part, bound);
                if (waiting is not null) AddBound(bound, waiting, waitingAs);
                waiting = null;
            }

            // The cursor is between items, where the next one would be written.
            Within(null, matcher.Next(null, null), matcher, bound);
        }

        void Within(Node? item, FormPart part, PartMatcher matcher, List<(Node Name, string Detail)> bound)
        {
            // Nothing is seen while the names themselves are being written.
            if (part.IsNameList) return;
            if (part.Parts is not null && item is { Kind: NodeKind.List })
            {
                var (inner, from) = PartMatcher.ForGroup(part);
                Items(item, from, inner, bound);
            }
            else if (part.Role != PartRole.Value || part.ByForm)
                foreach (var (name, detail) in bound) Add(name, detail);
        }

        // What an item that is before the cursor binds for what follows it.
        void Bound(Node item, FormPart part, List<(Node Name, string Detail)> bound)
        {
            if (part.IsNameList)
            {
                if (item.Kind != NodeKind.List) AddBound(bound, item, "parameter");
                else
                    foreach (var each in item.Children)
                        AddBound(bound, each.Kind == NodeKind.List && each.Children.Count > 0 ? each.Children[0] : each, "parameter");
            }
            else if (part.Role == PartRole.Binds) AddBound(bound, item, part.BoundAs ?? "bound name");
            else if (part.PassesOnBinds && item.Kind == NodeKind.List)
            {
                var (matcher, from) = PartMatcher.ForGroup(part);
                Node? waiting = null;
                var waitingAs = "";
                foreach (var each in item.Children.Skip(from))
                {
                    var inner = Next(ref matcher, each);
                    if (inner.BoundAfterNext)
                    {
                        (waiting, waitingAs) = (each, inner.BoundAs ?? "bound name");
                        continue;
                    }

                    Bound(each, inner, bound);
                    if (waiting is not null) AddBound(bound, waiting, waitingAs);
                    waiting = null;
                }
            }
        }

        static void AddBound(List<(Node, string)> bound, Node name, string detail) => bound.Add((name, detail));

        FormPart Next(ref PartMatcher matcher, Node item)
        {
            var keyword = item.Kind == NodeKind.Atom && text[item.Start] == ':' ? Word(item) : null;
            var head = item is { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } first, ..] } ? Word(first) : null;
            return matcher.Next(keyword, head);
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

            // A host's form of a name is never one of those below, whatever it is called.
            var special = forms.Find(head);
            if (special is { Native: not null })
            {
                if (!DefinedInText(text, head)) ByParts(form, special);
                continue;
            }

            switch (head)
            {
                case "=>":
                    Parameters(at(1), "parameter");
                    break;
                case "define" or "define-async" when at(1) is { Kind: NodeKind.List } signature:
                    Parameters(signature, "parameter", skip: 1);
                    break;
                case "defpattern" or "defmethod":
                    Parameters(at(2), "parameter");
                    break;
                case "if-let" or "when-let" or "doseq" or "dotimes" when at(1) is { Kind: NodeKind.List, Children: [var name, var value, ..] } pair:
                    if (value.End <= cursor && (value.Closed || value.Kind != NodeKind.List)) AddAll(name, head is "doseq" or "dotimes" ? "loop variable" : "bound name");
                    break;
                // The members of these are told by the forms above.
                case "defclass" or "definterface" or "reify" or "extend":
                    break;
                default:
                    if (special is { Scopes: true }) ByParts(form, special);
                    break;
            }
        }

        return found;
    }
}
