namespace Lispish;

/// <summary>
/// The names that <c>(import Type :as Name)</c> and <c>(import (Namespace Type...))</c> give to types, as they can be
/// read from the text without running it. What a macro or a function imports is not known this way.
/// </summary>
internal static class TypeAliases
{
    /// <summary>Each name that a parsed form gives, with the type it is written to stand for.</summary>
    public static IEnumerable<(Symbol Name, string Type)> In(List form)
    {
        if (form is not { Count: >= 2, First: Symbol { Package: null, Name: "import" } }) yield break;
        if (form is { Count: 4 } && form[1] is Symbol { Package: null } type && form[2] is KeywordValue { Name: "as" }
            && form[3] is Symbol { Package: null } alias)
            yield return (alias, type.Name);
        else if (form.Count == 2 && form[1] is List { Count: >= 2, First: Symbol { Package: null } space } group)
            foreach (var name in group.Rest.OfType<Symbol>().Where(n => n.Package is null))
                yield return (name, $"{space.Name}.{name.Name}");
    }

    /// <summary>The same, for a form of text that may not parse.</summary>
    public static IEnumerable<(Node Name, string Type)> In(string text, Node form)
    {
        string Word(Node node) => text[node.Start..Math.Min(node.End, text.Length)];
        if (form is not { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } head, ..] } || Word(head) != "import")
            yield break;
        if (form.Children is [_, { Kind: NodeKind.Atom } type, { Kind: NodeKind.Atom } key, { Kind: NodeKind.Atom } alias]
            && Word(key) == ":as")
            yield return (alias, Word(type));
        else if (form.Children is [_, { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } space, ..] } group])
            foreach (var name in group.Children.Skip(1).Where(c => c.Kind == NodeKind.Atom))
                yield return (name, $"{Word(space)}.{Word(name)}");
    }

    /// <summary>
    /// The .NET type that a name in a list of a namespace's types stands for, open if it is generic; null if there is none.
    /// </summary>
    public static string? Open(string full) =>
        new[] { "", "<>", "<,>", "<,,>", "<,,,>" }.Select(suffix => full + suffix)
            .FirstOrDefault(candidate => DotNet.TryFindType(candidate, out _));
}
