namespace Lispish;

// A name written with the type variables it declares, as in name<A,B>.
internal static class GenericName
{
    public static (string Name, IReadOnlyList<string> Variables) Split(string written)
    {
        var open = written.IndexOf('<');
        if (open <= 0 || written[^1] != '>') return (written, []);
        var variables = written[(open + 1)..^1].Split(',');
        return variables.All(v => v.Length > 0 && char.IsAsciiLetterUpper(v[0]) && v.All(char.IsAsciiLetterOrDigit))
            ? (written[..open], variables)
            : (written, []);
    }

    public static string Bare(string written) => Split(written).Name;

    public static Symbol Bare(Symbol written) =>
        Bare(written.Name) is var bare && bare.Length == written.Name.Length
            ? written
            : new Symbol(bare) { Position = written.Position };

    // The atom in a text without its type variables.
    public static Node Bare(string text, Node atom)
    {
        var word = text[atom.Start..atom.End];
        var bare = Bare(word);
        return bare.Length == word.Length ? atom : new Node(atom.Kind, atom.Start, atom.Parent) { End = atom.Start + bare.Length };
    }
}
