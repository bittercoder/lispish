namespace Lispish;

// The functions that a text's defprotocol forms declare, read without running them.
internal static class ProtocolText
{
    public sealed record Function(string Protocol, CallSignature Signature);

    public static Function? Find(string text, Syntax syntax, string name)
    {
        foreach (var form in syntax.Top)
        {
            if (form is not { Head: { } head, Children: [_, { Kind: NodeKind.Atom } protocol, ..] }
                || head.TextIn(text) != "defprotocol")
                continue;
            foreach (var written in form.Children.Skip(2))
                if (written is { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } named, { IsSequence: true } parameters, ..] }
                    && named.TextIn(text) == name)
                    return new(protocol.TextIn(text), Read(text, name, form, written, parameters));
        }

        return null;
    }

    private static CallSignature Read(string text, string name, Node form, Node written, Node parameters)
    {
        var signature = CallSignature.Of(name, parameters.Children.Select(p => p.TextIn(text))) with
        {
            IsFunction = true,
            Doc = Said(text, written.Children.ElementAtOrDefault(2)) ?? Said(text, form.Children.ElementAtOrDefault(2))
        };
        var marker = written.Children.FindIndex(c => c.TextIn(text) == ":returns");
        if (marker > 0 && written.Children.ElementAtOrDefault(marker + 1) is { } returns)
        {
            try
            {
                if (Parser.ParseAll(returns.TextIn(text)) is [var type])
                    signature = signature.Returning(TypeSyntax.Read(type));
            }
            catch (Exception e) when (e is ParseException or EvalException)
            {
                // Half-written: nothing is said of what it returns.
            }
        }

        return ComputedTypes.Resolve(signature, new Lazy<Func<Symbol, TypeExpr>>(() => TextTypes.Named(text)));
    }

    private static string? Said(string text, Node? node)
    {
        if (node is not { Kind: NodeKind.String }) return null;
        try
        {
            return Parser.ParseAll(node.TextIn(text)) is [StringValue said] ? said.Value : null;
        }
        catch (ParseException)
        {
            return null;
        }
    }
}
