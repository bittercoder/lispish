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

    public static Found? At(string text, Syntax syntax, int start, int cursor)
    {
        var chain = CompletionScope.Around(syntax, cursor);
        for (var depth = chain.Count - 1; depth >= 0; depth--)
        {
            var parameter = chain[depth];
            if (parameter.Kind != NodeKind.List || !IsParameter(text, parameter)) continue;

            var before = parameter.Children.Count(c => c.Start < start && c.End <= start);
            var marker = parameter.Children.FindIndex(c => Word(text, c) == ":type");
            var innermost = depth == chain.Count - 1;
            if (marker < 0)
                return innermost && before is 1 or 2 ? new(Part.Marker) : null;
            if (before <= marker)
                return innermost && before == 1 && marker + 1 < parameter.Children.Count
                    ? new(Part.Default, Written: parameter.Children[marker + 1])
                    : null;
            if (innermost) return before == marker + 1 ? new(Part.Type) : null;
            return InType(text, chain[^1], start);
        }

        return null;
    }

    // Whether a list is part of a type that a parameter is written with.
    public static bool IsInType(string text, Node list)
    {
        for (var child = list; child.Parent is { } parent; child = parent)
            if (parent.Kind == NodeKind.List && IsParameter(text, parent)
                && parent.Children.FindIndex(c => Word(text, c) == ":type") is var marker and >= 0
                && parent.Children.IndexOf(child) > marker)
                return true;
        return false;
    }

    // The atoms that name types, in the types that parameters are written with.
    public static IEnumerable<Node> Names(string text, IEnumerable<Node> nodes)
    {
        foreach (var node in nodes)
        {
            var marker = node.Kind == NodeKind.List && IsParameter(text, node)
                ? node.Children.FindIndex(c => Word(text, c) == ":type")
                : -1;
            var found = marker < 0
                ? Names(text, node.Children)
                : Names(text, node.Children.Take(marker)).Concat(node.Children.Skip(marker + 1).SelectMany(c => Named(text, c)));
            foreach (var name in found) yield return name;
        }
    }

    // The names of types in one type: all but the operators, the values of a set and the code of a test.
    private static IEnumerable<Node> Named(string text, Node type)
    {
        if (type.Kind == NodeKind.Atom)
        {
            var word = Word(text, type);
            return word is "nil" || word.Length == 0 || word[0] is ':' or '"' or '#' || char.IsAsciiDigit(word[0]) ? [] : [type];
        }

        if (type is not { Head: { } head }) return [];
        var arguments = type.Children.Skip(1);
        return Word(text, head) switch
        {
            "one-of" or "suggest" => [],
            "where" => arguments.Take(1).SelectMany(c => Named(text, c)),
            _ => arguments.SelectMany(c => Named(text, c))
        };
    }

    private static Found InType(string text, Node list, int start)
    {
        if (list.Children.Count == 0 || list.Children[0].Start >= start) return new(Part.Operator, List: list);
        var head = Word(text, list.Children[0]);
        var before = list.Children.Skip(1).Count(c => c.Start < start && c.End <= start);
        var last = before > 0 ? Word(text, list.Children[before]) : "";
        var part = head switch
        {
            _ when last.StartsWith(':') && last != ":type" => Part.Other,
            "Integer" or "Number" or "String" => Part.Bounds,
            "or" => Part.Type,
            "where" => before == 0 ? Part.Type : Part.Other,
            "List" or "Vector" or "Set" or "LazySeq" or "Array" or "Seq" => before == 0 ? Part.Type : Part.Bounds,
            "Map" => before < 2 ? Part.Type : Part.Bounds,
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
        var word = Evaluator.Unprefixed(Word(text, head));
        return TextDefinition.FunctionParameters(text, form) == parent
            || word is "defmacro" or "defn" or "defn-async" && TextDefinition.Of(text, form)?.Parameters == parent
            || DefinitionHeads.IsDefine(word) && TextDefinition.Of(text, form) is { } found && found.Parameters == parent;
    }

    private static string Word(string text, Node node) => text[node.Start..Math.Min(node.End, text.Length)];
}
