namespace Lispish;

// Where the cursor is in the writing of a parameter's type, found from the shape of the text alone.
internal static class TypePlace
{
    internal enum Part
    {
        // After a parameter's name, where :type can follow.
        Marker,
        // Where a type is written.
        Type,
        // The first word of a type in brackets.
        Operator,
        // Where a key of a computed type, or a parameter or value of a match-arg, is written.
        Key,
        // Where the bounds of a type are written.
        Bounds,
        // A default, whose type is written after it.
        Default,
        // Elsewhere in a type, as in the values of a set.
        Other
    }

    /// <param name="Part">What is written at the cursor.</param>
    /// <param name="Head">The operator of the list the cursor is in, for the bounds it takes and for its signature.</param>
    /// <param name="Written">The type, for a default.</param>
    /// <param name="List">The list in the type that the cursor is in, or null.</param>
    internal sealed record Found(Part Part, string Head = "", Node? Written = null, Node? List = null);

    public const string Defaulted = "default";

    // The test of a where is code, though it is written in a type.
    private static bool IsInTest(string text, Node list)
    {
        for (var child = list; child.Parent is { } parent; child = parent)
            if (parent.Head is { } head && Word(text, head) == "where" && parent.Children.IndexOf(child) == 2
                && IsWrittenInType(text, parent))
                return true;
        return false;
    }

    public static Found? At(string text, Syntax syntax, int start, int cursor)
    {
        var chain = CompletionScope.Around(syntax, cursor);
        if (chain.Count > 0 && IsInTest(text, chain[^1])) return null;
        // What a key of metadata is given is no parameter, though it is written where one might be.
        if (chain.Any(list => list.Children is [var first, ..] && Word(text, first) == ":meta")) return null;
        // After the name of a deftype, or its doc.
        for (var depth = chain.Count - 1; depth >= 0; depth--)
        {
            var form = chain[depth];
            if (!IsDeftype(text, form)) continue;
            if (depth < chain.Count - 1)
            {
                if (IsAliased(text, form, chain[depth + 1])) return InType(text, chain[^1], start);
                continue;
            }

            var before = form.Children.Count(c => c.Start < start && c.End <= start);
            if (before == 2 || before == 3 && form.Children[2].Kind == NodeKind.String
                || before > 2 && Word(text, form.Children[before - 1]) == ":distinct")
                return new(Part.Type);
        }

        // After :returns, either the type itself or inside it.
        for (var depth = chain.Count - 1; depth >= 0; depth--)
        {
            var form = chain[depth];
            var at = form.Children.FindIndex(c => c.Start < start && c.End <= start && Word(text, c) == ":returns");
            if (at < 1 || !IsResultMarker(text, form, at)) continue;
            var written = form.Children.Count(c => c.Start < start && c.End <= start);
            if (depth == chain.Count - 1)
            {
                if (written == at + 1) return new(Part.Type);
                continue;
            }

            if (form.Children.IndexOf(chain[depth + 1]) == at + 1) return InType(text, chain[^1], start);
        }

        for (var depth = chain.Count - 1; depth >= 0; depth--)
        {
            var parameter = chain[depth];
            if (parameter.Kind != NodeKind.List || !IsParameter(text, parameter)) continue;

            var before = parameter.Children.Count(c => c.Start < start && c.End <= start);
            var marker = parameter.Children.FindIndex(c => Word(text, c) == ":type");
            var innermost = depth == chain.Count - 1;
            if (marker < 0)
            {
                // Where the parameter may have a default, a value can be written here as well as :type.
                var defaulted = parameter.Parent!.Children.TakeWhile(c => c != parameter)
                    .Any(c => Word(text, c) is "&key" or "&optional");
                return innermost && before is 1 or 2
                    ? new(Part.Marker, defaulted && before == 1 ? Defaulted : "")
                    : null;
            }
            if (before <= marker)
                return innermost && before == 1 && marker + 1 < parameter.Children.Count
                    ? new(Part.Default, Written: parameter.Children[marker + 1])
                    : null;
            if (innermost) return before == marker + 1 ? new(Part.Type) : null;
            return InType(text, chain[^1], start);
        }

        return null;
    }

    // Whether the :returns at this place is that of a function, following its parameters and perhaps a doc.
    private static bool IsResultMarker(string text, Node form, int at)
    {
        var parameters = at > 1 && form.Children[at - 1].Kind == NodeKind.String ? at - 2 : at - 1;
        if (parameters < 1 || form.Children[0].Kind != NodeKind.Atom) return false;
        if (IsSignature(text, form, form.Children[parameters])) return true;
        var word = Evaluator.Unprefixed(Word(text, form.Children[0]));
        return (word == "defmacro" || DefinitionHeads.IsDefn(word) || DefinitionHeads.IsLambda(word))
            && form.Children[parameters].IsSequence;
    }

    // Whether this is the type that follows the :returns of a form.
    private static bool IsResult(string text, Node form, Node child) =>
        IsResultAt(text, form, form.Children.IndexOf(child));

    private static bool IsResultAt(string text, Node form, int at) =>
        at > 1 && form.Kind == NodeKind.List && Is(text, form.Children[at - 1], ":returns")
        && IsResultMarker(text, form, at - 1);

    private static bool IsDeftype(string text, Node form) => form.Head is { } head && Is(text, head, "deftype");

    // Whether this is the type that a deftype gives its name to.
    private static bool IsAliased(string text, Node form, Node child) =>
        IsDeftype(text, form) && IsAliasedAt(form, form.Children.IndexOf(child));

    // Of a deftype.
    private static bool IsAliasedAt(Node form, int at) => at >= 2 && form.Children[at].Kind != NodeKind.String;

    // Whether a list is part of a type that a parameter, a result or a deftype is written with.
    public static bool IsInType(string text, Node list) => !IsInTest(text, list) && IsWrittenInType(text, list);

    private static bool IsWrittenInType(string text, Node list)
    {
        for (var child = list; child.Parent is { } parent; child = parent)
            if (IsResult(text, parent, child) || IsAliased(text, parent, child)
                || parent.Kind == NodeKind.List && IsParameter(text, parent)
                && parent.Children.FindIndex(c => Word(text, c) == ":type") is var marker and >= 0
                && parent.Children.IndexOf(child) > marker)
                return true;
        return false;
    }

    // The atoms that name types, in the types that parameters are written with.
    public static IEnumerable<Node> Names(string text, IEnumerable<Node> nodes) =>
        Written(text, nodes).SelectMany(type => Named(text, type));

    // The types that are written: of parameters, of results and of what deftype names.
    public static IEnumerable<Node> Written(string text, IEnumerable<Node> nodes)
    {
        var written = new List<Node>();
        foreach (var node in nodes) Gather(text, node, written);
        return written;
    }

    // Every node of a document is visited at each change, so a node with no type allocates nothing here.
    private static void Gather(string text, Node node, List<Node> written)
    {
        var children = node.Children;
        if (children.Count == 0) return;

        var marker = -1;
        if (node.Kind == NodeKind.List)
            for (var i = 0; marker < 0 && i < children.Count; i++)
                if (Is(text, children[i], ":type"))
                    marker = i;
        // Asked only of a list with a :type in it, as it takes words from the text.
        if (marker >= 0 && !IsParameter(text, node)) marker = -1;

        for (var i = 0; i < (marker < 0 ? children.Count : marker); i++) Gather(text, children[i], written);
        for (var i = marker < 0 ? children.Count : marker + 1; i < children.Count; i++) written.Add(children[i]);

        // Those of the result are found again by the walk above, which takes it for code.
        var deftype = IsDeftype(text, node);
        for (var i = 1; i < children.Count; i++)
            if (IsResultAt(text, node, i) || deftype && IsAliasedAt(node, i))
                written.Add(children[i]);
    }

    private static bool Is(string text, Node node, string word) =>
        text.AsSpan(node.Start, Math.Min(node.End, text.Length) - node.Start).SequenceEqual(word);

    // The names of types in one type: all but the operators, the values of a set and the code of a test.
    private static IEnumerable<Node> Named(string text, Node type)
    {
        if (type.Kind == NodeKind.Atom)
        {
            var word = Word(text, type);
            var number = char.IsAsciiDigit(word[0]) || word is ['-' or '+', var digit, ..] && char.IsAsciiDigit(digit);
            return word is "nil" || word[0] is ':' or '"' or '#' || number ? [] : [type];
        }

        // Every second item of a shape is a type, as are the parameters of an fn.
        if (type.Kind == NodeKind.Braces) return type.Children.Where((_, i) => i % 2 == 1).SelectMany(c => Named(text, c));
        if (type.Kind == NodeKind.Vector)
            return type.Children.Where(c => c.Kind != NodeKind.Atom || Word(text, c) is not ("&" or "&key"))
                .SelectMany(c => Named(text, c));
        if (type is not { Head: { } head }) return [];
        var arguments = type.Children.Skip(1);
        return Word(text, head) switch
        {
            "one-of" or "suggest" => [],
            "where" => arguments.Take(1).SelectMany(c => Named(text, c)),
            MatchType.Word => arguments.Where((c, i) => i != 1 && Word(text, c) != "_").SelectMany(c => Named(text, c)),
            MatchArg.Word => arguments.Skip(1).Where((_, i) => i % 2 == 1).SelectMany(c => Named(text, c)),
            _ => arguments.SelectMany(c => Named(text, c))
        };
    }

    private static Found InType(string text, Node list, int start)
    {
        if (list.Kind == NodeKind.Vector) return new(Part.Type, List: list);
        if (list.Kind == NodeKind.Braces)
            return new(list.Children.Count(c => c.Start < start && c.End <= start) % 2 == 1 ? Part.Type : Part.Other, List: list);
        if (list.Children.Count == 0 || list.Children[0].Start >= start) return new(Part.Operator, List: list);
        var head = Word(text, list.Children[0]);
        var before = list.Children.Skip(1).Count(c => c.Start < start && c.End <= start);
        var last = before > 0 ? Word(text, list.Children[before]) : "";
        var part = head switch
        {
            "Pick" or "Omit" or "Get" => before == 0 ? Part.Type : Part.Key,
            "Merge" or "Partial" or "KeysOf" => Part.Type,
            MatchArg.Word => before == 0 || before % 2 == 1 ? Part.Key : Part.Type,
            MatchType.Word => before == 1 ? Part.Other : Part.Type,
            _ when last.StartsWith(':') && last != ":type" => Part.Other,
            "Integer" or "Number" or "String" => Part.Bounds,
            "or" or "and" or "Tuple" or "Optional" => Part.Type,
            "fn" => before == 1 ? Part.Type : Part.Other,
            "where" => before == 0 ? Part.Type : Part.Other,
            "List" or "Vector" or "Set" or "LazySeq" or "Array" or "Seq" => before == 0 ? Part.Type : Part.Bounds,
            "Map" or DictionaryTypes.Name => before < 2 ? Part.Type : Part.Bounds,
            // Another type may be narrowed by a constraint of the program's own.
            _ when head.Length > 0 && (char.IsUpper(head[0]) || head.Contains('.')) => Part.Bounds,
            _ => Part.Other
        };
        return new(part, head, List: list);
    }

    // Whether a list is one parameter with its parts: in the parameters of a function or macro, or the name of a def.
    private static bool IsParameter(string text, Node list)
    {
        if (list.Parent is not { } parent) return false;
        if (parent.Children is [{ Kind: NodeKind.Atom } definer, var named, ..] && named == list
            && Word(text, definer) == "def")
            return true;
        if (parent.Parent is not { Children: [{ Kind: NodeKind.Atom } head, ..] } form) return false;
        if (IsSignature(text, form, parent)) return true;
        var word = Evaluator.Unprefixed(Word(text, head));
        return TextDefinition.FunctionParameters(text, form) == parent
            || word is "defmacro" or "defn" or "defn-async" && TextDefinition.Of(text, form)?.Parameters == parent
            || DefinitionHeads.IsDefine(word) && TextDefinition.Of(text, form) is { } found && found.Parameters == parent;
    }

    // Whether this is the parameter vector of a function of a protocol, as (show [x] ...) in a defprotocol.
    private static bool IsSignature(string text, Node form, Node parameters) =>
        form.Parent is { Head: { } outer } && Word(text, outer) == "defprotocol"
        && form.Children.IndexOf(parameters) == 1;

    private static string Word(string text, Node node) => text[node.Start..Math.Min(node.End, text.Length)];
}
