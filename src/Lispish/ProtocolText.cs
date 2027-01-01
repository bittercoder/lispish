using System.Runtime.CompilerServices;

namespace Lispish;

// The functions that a text's defprotocol forms declare, read without running them.
internal static class ProtocolText
{
    public sealed record Written(string Protocol, Node Signature, Node Parameters);

    public sealed record Function(string Protocol, CallSignature Signature)
    {
        // What is said of it, as markdown.
        public string Markdown
        {
            get
            {
                var note = Signature.TypeNote();
                return $"```lispish\n{Signature}\n```\nfunction of the protocol {Protocol}"
                    + (Signature.Doc is null ? "" : $"\n\n{Signature.Doc}") + (note is null ? "" : $"\n\n{note}");
            }
        }
    }

    // Read once from each tree, as every name that is not otherwise defined asks.
    private static readonly ConditionalWeakTable<Syntax, Dictionary<string, Written>> Read = new();

    public static IReadOnlyDictionary<string, Written> All(string text, Syntax syntax) =>
        Read.GetValue(syntax, read =>
        {
            var found = new Dictionary<string, Written>();
            Visit(text, read.Top, found);
            return found;
        });

    public static Function? Find(string text, Syntax syntax, string name) =>
        All(text, syntax).GetValueOrDefault(name) is { } written
            ? new(written.Protocol, SignatureOf(text, name, written))
            : null;

    private static void Visit(string text, List<Node> level, Dictionary<string, Written> found)
    {
        foreach (var node in level.Where(n => n.IsContainer))
        {
            if (node.Children is [{ Kind: NodeKind.Atom } head, { Kind: NodeKind.Atom } protocol, ..]
                && head.TextIn(text) == "defprotocol")
                foreach (var each in node.Children.Skip(2))
                    if (each is { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } named, { IsSequence: true } parameters, ..] })
                        found[named.TextIn(text)] = new(protocol.TextIn(text), each, parameters);
            Visit(text, node.Children, found);
        }
    }

    private static CallSignature SignatureOf(string text, string name, Written written)
    {
        var signature = CallSignature.Of(name, written.Parameters.Children.Select(p => p.TextIn(text))) with { IsFunction = true };
        if (HalfWritten.Forms(text, written.Signature.Start, written.Signature.End) is [var form])
        {
            try
            {
                var (_, _, _, returns, doc) = Evaluator.ReadSignature(form);
                signature = signature with { Doc = doc };
                if (returns is not null) signature = signature.Returning(TypeSyntax.Read(returns));
            }
            catch (EvalException)
            {
                // Half-written or wrong: only its parameters are said.
            }
        }

        return ComputedTypes.Resolve(signature, new Lazy<Func<Symbol, TypeExpr>>(() => TextTypes.Named(text)));
    }
}
