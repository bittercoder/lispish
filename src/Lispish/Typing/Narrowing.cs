namespace Lispish;

// Where in a text a (matches? type name) is known to have held: the branch that runs only if it did.
internal static class Narrowing
{
    /// <summary>A test that held: the type as written, and the name that it was asked of.</summary>
    public readonly record struct Guard(Node Type, Node Name);

    /// <summary>The type of a guard as data, or null where it is half written.</summary>
    public static SExprBase? Read(string text, Node type)
    {
        try
        {
            return Parser.ParseAll(text[type.Start..Math.Min(type.End, text.Length)]) is [var one] ? one : null;
        }
        catch (ParseException)
        {
            return null;
        }
    }

    /// <summary>The tests of <paramref name="name"/> that have held at <paramref name="offset"/>, the nearest first.</summary>
    public static IEnumerable<Guard> At(string text, Syntax syntax, int offset, string name)
    {
        string Word(Node node) => text[node.Start..Math.Min(node.End, text.Length)];
        string Head(Node node) => node is { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } head, ..] }
            ? Evaluator.Unprefixed(Word(head))
            : "";

        // What is known where the test is truthy.
        IEnumerable<Guard> Of(Node test) => Head(test) switch
        {
            "matches?" when test.Children is [_, var type, { Kind: NodeKind.Atom } asked] && Word(asked) == name =>
                [new Guard(type, asked)],
            "and" => test.Children.Skip(1).SelectMany(Of),
            _ => []
        };

        foreach (var form in CompletionScope.Around(syntax, offset).AsEnumerable().Reverse())
        {
            var parts = form.Children;
            var at = parts.FindLastIndex(part => part.Start <= offset);
            if (at < 2) continue;
            var guards = Head(form) switch
            {
                "when" => Of(parts[1]),
                "if" when at == 2 => Of(parts[1]),
                "and" => parts.Skip(1).Take(at - 1).SelectMany(Of),
                "cond" when at % 2 == 0 => Of(parts[at - 1]),
                _ => []
            };
            foreach (var guard in guards) yield return guard;
        }
    }
}
