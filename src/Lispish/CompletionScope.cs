namespace Lispish;

/// <summary>
/// The names that a form binds for what is written inside it: parameters, let names, loop variables and the like. They are
/// found from the shape of the text alone, so they are known while the text is being typed and does not yet parse.
/// </summary>
internal static class CompletionScope
{
    /// <summary>A name bound around the cursor: how it came to be bound and where it is written.</summary>
    public readonly record struct Local(string Name, string Detail, Node At);

    public const string DefinedAround = "defined in the form around";

    /// <summary>The lists that the cursor is inside, outermost first.</summary>
    public static List<Node> Around(Syntax syntax, int cursor)
    {
        var chain = new List<Node>();
        for (var list = syntax.Around(cursor); list is not null; list = list.Parent) chain.Add(list);
        chain.Reverse();
        return chain;
    }

    /// <summary>The names that can be seen at the cursor from the forms around it, the nearest binding first, each with how it came to be bound.</summary>
    public static IReadOnlyList<Local> Locals(
        string text, Syntax syntax, int cursor, int typing, FormRegistry forms)
    {
        var chain = Around(syntax, cursor);
        var seen = FormsInText.Of(text, forms, syntax);
        var found = new List<Local>();
        string Word(Node node) => text[node.Start..Math.Min(node.End, text.Length)];

        void Add(Node name, string detail, bool hoisted = false)
        {
            if (name.Kind != NodeKind.Atom || name.Start == typing || name.End > cursor && !hoisted) return;
            var word = Word(name);
            if (word.Length > 0 && word[0] is not (':' or '&' or '#' or '\'' or '"') && !char.IsAsciiDigit(word[0])) found.Add(new(word, detail, name));
        }

        // The form being walked by its parts, where its shape says the types of them.
        (Node Form, ShapeTyping Typing)? introduced = null;

        void Parameters(Node? parameters, string detail, int skip = 0)
        {
            if (parameters is not { IsSequence: true } || cursor < parameters.End && parameters.Closed || cursor <= parameters.End && !parameters.Closed) return;
            foreach (var written in parameters.Children.Skip(skip))
            {
                // In (name :type T), or ({:keys [a]} :type T), what comes before :type is the parameter.
                var parameter = written is { Kind: NodeKind.List, Children: [var first, .., var keyword, _] }
                    && text[keyword.Start..keyword.End] == ":type" ? first : written;
                if (parameter.IsSequence) { if (parameter.Children.Count > 0) Add(parameter.Children[0], detail); }
                else Add(parameter, detail);
            }
        }

        // What a form walked by its parts has bound by the time it comes to what is at the cursor.
        void ByParts(Node form, FormShape shape, ShapeTyping? typing = null)
        {
            introduced = typing is null ? null : (form, typing);
            var bound = new List<(Node Name, string Detail)>();
            var listFirst = form.Children.Count > 1 && form.Children[1].Kind == NodeKind.List;
            var matcher = PartMatcher.ForForm(shape.PartsFor(listFirst));
            // The cursor is between items, where the next one would be written, unless one of them has it.
            if (Items(form, 1, ref matcher, bound)) Within(null, matcher.Next(null, null), matcher, bound);
        }

        // Matches the items of a list, gathering what they bind, up to the one the cursor is in or before. That one sees
        // what has been gathered, unless it is a value, which is evaluated before the form. False if one has the cursor.
        bool Items(Node list, int from, ref PartMatcher matcher, List<(Node Name, string Detail)> bound)
        {
            Node? waiting = null; // a name that the next item does not see
            var waitingAs = "";
            foreach (var item in list.Children.Skip(from))
            {
                if (item.Start >= cursor) break;
                var atCursor = item.IsContainer
                    ? cursor < item.End || !item.Closed && cursor <= item.End
                    : item.Start == typing && cursor <= item.End;
                var part = matcher.NextOf(text, item);
                if (atCursor)
                {
                    Within(item, part, matcher, bound);
                    return false;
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

            return true;
        }

        void Within(Node? item, FormPart part, PartMatcher matcher, List<(Node Name, string Detail)> bound)
        {
            // Nothing is seen while the names themselves are being written.
            if (part.Special == PartSpecial.NameList) return;
            if (introduced is var (written, typing) && typing.IsBody(part))
                foreach (var (name, _) in typing.Introduces) found.Add(new(name.Name, "bound name", written.Children[0]));
            if (part.Parts is not null && item is { IsSequence: true })
            {
                var (inner, from) = PartMatcher.ForGroup(part);
                if (Items(item, from, ref inner, bound)) Within(null, inner.Next(null, null), inner, bound);
            }
            else if (part.Role != PartRole.Value || part.ByForm)
                foreach (var (name, detail) in bound) Add(name, detail);
        }

        // What an item that is before the cursor binds for what follows it. What a form defines is offered as that.
        void Bound(Node item, FormPart part, List<(Node Name, string Detail)> bound)
        {
            if (part.Special == PartSpecial.NameList)
            {
                if (!item.IsSequence) AddBound(bound, item, "parameter");
                else
                    foreach (var each in item.Children)
                        AddBound(bound, each.IsSequence && each.Children.Count > 0 ? each.Children[0] : each, "parameter");
            }
            else if (part.Role == PartRole.Binds)
            {
                if (part.Defined is null) AddBound(bound, item, part.BoundAs ?? "bound name");
            }
            else if (part.PassesOnBinds && item.IsSequence)
            {
                var (matcher, from) = PartMatcher.ForGroup(part);
                Items(item, from, ref matcher, bound);
            }
        }

        // A pattern binds the names in it.
        static void AddBound(List<(Node, string)> bound, Node name, string detail)
        {
            if (name.Kind == NodeKind.Atom) bound.Add((name, detail));
            else
                foreach (var each in name.Children) AddBound(bound, each, detail);
        }

        for (var depth = chain.Count - 1; depth >= 0; depth--)
        {
            var first = found.Count;
            var form = chain[depth];
            var children = form.Children;
            if (form.Kind != NodeKind.List || children.Count == 0 || children[0].Kind != NodeKind.Atom) continue;
            var written = Word(children[0]);
            var head = Evaluator.Unprefixed(written);
            var at = (int index) => index < children.Count ? children[index] : null;

            // The defines of a body can be used throughout it.
            foreach (var child in children.Skip(1))
                    if (child.Kind == NodeKind.List && child.Children is [{ Kind: NodeKind.Atom } definer, var named, ..]
                        && DefinitionHeads.IsDefinition(Evaluator.Unprefixed(Word(definer))))
                        Add(named.Kind == NodeKind.List ? named.Children.FirstOrDefault() ?? named : named, DefinedAround, hoisted: true);

            // The members of a class, an interface or an object, and the methods that a protocol is extended with.
            var parent = depth > 0 ? chain[depth - 1] : null;
            var parentHead = parent is { Head: { } ph } ? Word(ph) : null;
            if (FormHelp.MemberForm(text, form)?.Head is { } member)
            {
                if (member is "method" or "static") Parameters(at(2), "parameter");
                else if (member == "constructor") Parameters(at(1), "parameter");
            }
            else if (parentHead is "property" or "event" or ":implements" or ":extends" or "definterface" or "extend")
                Parameters(at(1), "parameter");

            // What a macro or a host's form says of its own parts is all that there is to go by.
            var special = seen.Find(written);
            if (special is { ByPartsOnly: true })
            {
                if (special.Described is { } own) ByParts(form, own, special.Typing);
                found.Reverse(first, found.Count - first);
                continue;
            }

            // A name that the text defines is the program's own, whatever it is called, unless lisp/ is written.
            if (seen.IsOwn(written))
            {
                found.Reverse(first, found.Count - first);
                continue;
            }

            switch (head)
            {
                case var _ when DefinitionHeads.IsDefn(head) && TextDefinition.Of(text, form) is { } definition:
                    Parameters(definition.Parameters, "parameter");
                    break;
                case "=>":
                    Parameters(at(1), "parameter");
                    break;
                case var _ when DefinitionHeads.IsDefine(head) && head != "def" && at(1) is { Kind: NodeKind.List } signature:
                    Parameters(signature, "parameter", skip: 1);
                    break;
                case "defpattern":
                    Parameters(at(2), "parameter");
                    break;
                // The members of these are told by the forms above.
                case "defclass" or "definterface" or "reify" or "extend":
                    break;
                default:
                    if (special is { Scopes: true, Described: { } shape }) ByParts(form, shape);
                    break;
            }

            // Of the bindings of one form, a later one hides an earlier one.
            found.Reverse(first, found.Count - first);
        }

        return found;
    }
}
