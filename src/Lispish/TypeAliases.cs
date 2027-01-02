namespace Lispish;

/// <summary>
/// The names that <c>(import Namespace.Type)</c>, <c>(import Type :as Name)</c> and <c>(import (Namespace Type...))</c> give to types, as they can be
/// read from the text without running it. What a macro or a function imports is not known this way.
/// </summary>
internal static class TypeAliases
{
    /// <summary>Each name that a parsed form gives, with the type it is written to stand for.</summary>
    public static IEnumerable<(Symbol Name, string Type)> In(List form)
    {
        if (form is not { Count: >= 2 } || !Evaluator.Is(form.First, "import")) yield break;
        if (form is { Count: 4 } && form[1] is Symbol { Package: null } type && form[2] is KeywordValue { Name: "as" }
            && form[3] is Symbol { Package: null } alias)
            yield return (alias, type.Name);
        else if (form.Count == 2 && form[1] is Symbol { Package: null } whole && IsType(whole.Name)
                 && OfType(whole.Name) is var (shortName, full))
            yield return (ShortSymbol(whole, shortName), full);
        else if (form.Count == 2 && form[1] is List { Count: >= 2, First: Symbol { Package: null } space } group)
            foreach (var name in group.Rest.OfType<Symbol>().Where(n => n.Package is null))
                yield return (name, $"{space.Name}.{name.Name}");
    }

    /// <summary>The same, for a form of text that may not parse.</summary>
    public static IEnumerable<(Node Name, string Type)> In(string text, Node form)
    {
        string Word(Node node) => text[node.Start..Math.Min(node.End, text.Length)];
        if (form is not { Head: { } head } || Word(head) != "import")
            yield break;
        if (form.Children is [_, { Kind: NodeKind.Atom } type, { Kind: NodeKind.Atom } key, { Kind: NodeKind.Atom } alias]
            && Word(key) == ":as")
            yield return (alias, Word(type));
        else if (form.Children is [_, { Kind: NodeKind.Atom } whole] && IsType(Word(whole))
                 && OfType(Word(whole)) is var (_, full))
            yield return (ShortNode(Word(whole), whole), full);
        else if (form.Children is [_, { Head: { } space } group])
            foreach (var name in group.Children.Skip(1).Where(c => c.Kind == NodeKind.Atom))
                yield return (name, $"{Word(space)}.{Word(name)}");
    }

    /// <summary>The name that importing a type by its full name gives it: the last part, without type arguments.</summary>
    public static string ShortName(string full) => full.Split('<')[0].Split('.', '+')[^1];

    /// <summary>
    /// The name and type that importing <paramref name="full"/> by itself gives, open if it is generic; null if it is no
    /// type, or a generic one with its arguments.
    /// </summary>
    public static (string Name, string Type)? OfType(string full)
    {
        var open = full.IndexOf('<') is var bracket && bracket < 0 ? Open(full)
            : full[bracket..] is ['<', .., '>'] arguments && arguments.AsSpan(1, arguments.Length - 2).Trim(',').IsEmpty
                && DotNet.TryFindType(full, out _) ? full
            : null;
        return open is null ? null : (ShortName(full), open);
    }

    /// <summary>Gives a scope the name that an import gives a type, which may be written with names given before it.</summary>
    public static void Define(Environment scope, string name, string type)
    {
        var full = Evaluator.ExpandAliases(type, scope);
        scope.DefineAlias(name, Open(full) ?? full);
    }

    // The name is given where the last part of the type's name is written, so that tools find it in the text.
    private static Symbol ShortSymbol(Symbol whole, string shortName)
    {
        var at = whole.Position;
        return new Symbol(shortName)
        {
            Position = at.IsKnown ? at.Moved(at.Line, at.Column + Offset(whole.Name)) : at
        };
    }

    private static Node ShortNode(string written, Node whole)
    {
        var start = whole.Start + Offset(written);
        return new Node(NodeKind.Atom, start, whole.Parent) { End = start + ShortName(written).Length };
    }

    private static int Offset(string full) => full.Split('<')[0].LastIndexOfAny(['.', '+']) + 1;

    // A name that is a namespace and a type is taken as the namespace.
    internal static bool IsType(string name) => name.Contains('<') || DotNet.Children(name).Count == 0;

    /// <summary>
    /// The .NET type that a name in a list of a namespace's types stands for, open if it is generic; null if there is none.
    /// </summary>
    public static string? Open(string full) =>
        new[] { "", "<>", "<,>", "<,,>", "<,,,>" }.Select(suffix => full + suffix)
            .FirstOrDefault(candidate => DotNet.TryFindType(candidate, out _));
}
