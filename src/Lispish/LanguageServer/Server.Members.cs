namespace Lispish.LanguageServer;

/// <summary>
/// Calls that name a member of a class the workspace defines with <c>defclass</c>: <c>(new Class argument...)</c> and
/// <c>(Class:Member argument...)</c> for a static member. Instance members are called on objects whose class is not known
/// from the text, so they are left alone.
/// </summary>
internal sealed partial class Server
{
    private sealed record MemberCall(Node Call, string Name, List<CallSignature> Signatures, List<Node> Arguments);

    private IEnumerable<MemberCall> MemberCalls(FileInfo file, string text, Syntax syntax, Spans opaque,
        Dictionary<string, Syntax> syntaxOf)
    {
        IEnumerable<MemberCall> Visit(List<Node> nodes, string? parentHead, bool parentIsStep)
        {
            for (var place = 0; place < nodes.Count; place++)
            {
                var node = nodes[place];
                if (!node.IsContainer) continue;
                if (opaque.Holds(new TextRange(node.Start, node.End)) || IsQuoted(text, node)) continue;
                var head = node is { Head: { } h } ? h : null;
                var name = head is null ? null : text[head.Start..head.End];
                var clause = IsClausePlace(parentHead, place, parentIsStep);
                if (name is not null && !clause && !HasSplice(text, node)
                    && MemberCallOf(file, text, node, name, syntaxOf) is { } call)
                    yield return call;
                var isStep = clause && parentHead is not null && IsThread(parentHead);
                foreach (var inner in Visit(node.Children, name, isStep)) yield return inner;
            }
        }

        return Visit(syntax.Top, null, false);
    }

    private static bool IsQuoted(string text, Node node) =>
        node.Start > 0 && text[node.Start - 1] is '\'' or '`'
        || node.Children is [{ Kind: NodeKind.Atom } head, ..] && text[head.Start..head.End] is "quote" or "quasiquote";

    private MemberCall? MemberCallOf(FileInfo file, string text, Node call, string head, Dictionary<string, Syntax> syntaxOf)
    {
        if (head == "new" && call.Children is [_, { Kind: NodeKind.Atom } type, ..])
        {
            var typeName = text[type.Start..type.End];
            return ClassForm(file, typeName, syntaxOf) is { } found && Constructors(found.Text, found.Form) is { } signatures
                ? new MemberCall(call, $"new {typeName}", [.. signatures.Select(p => CallSignature.Of($"new {typeName}", p))], call.Children.Skip(2).ToList())
                : null;
        }

        var colon = head.IndexOf(':');
        if (colon <= 0 || colon == head.Length - 1 || ClassForm(file, head[..colon], syntaxOf) is not { } owner) return null;
        return Statics(owner.Text, owner.Form, head[(colon + 1)..]) is { } statics
            ? new MemberCall(call, head, [.. statics.Select(p => CallSignature.Of(head, p))], call.Children.Skip(1).ToList())
            : null;
    }

    // The written form of the one defclass that a type name means.
    private (string Text, Node Form)? ClassForm(FileInfo file, string typeName, Dictionary<string, Syntax> syntaxOf)
    {
        if (_crossFile.OriginOf(file, typeName) is not { } origin) return null;
        var named = origin.File.Named(origin.Name).Where(d => d.SymbolKind != 6).ToList();
        if (named is not [{ Form: "defclass", Broken: false } definition]) return null;
        if (!syntaxOf.TryGetValue(origin.File.Uri, out var other)) syntaxOf[origin.File.Uri] = other = Syntax.Of(origin.File.Text);
        return other.Top.FirstOrDefault(n => n.Kind == NodeKind.List && n.Start == definition.Start) is { } form
            ? (origin.File.Text, form)
            : null;
    }

    private static string Word(string text, Node node) => text[node.Start..node.End];

    private static IEnumerable<Node> ClassMembers(string text, Node form, string head) =>
        form.Children.Skip(2).Where(m => m.Kind == NodeKind.List && m.Children is [{ Kind: NodeKind.Atom } first, ..] && Word(text, first) == head);

    private static bool Extends(string text, Node form) => ClassMembers(text, form, ":extends").Any();

    // Names of written parameters, after a leading this: a name, or (name Type).
    private static List<string> ParameterNames(string text, Node parameters, int skip) =>
        [.. parameters.Children.Skip(skip).Select(p => p.Kind == NodeKind.List && p.Children.Count > 0 ? Word(text, p.Children[0]) : Word(text, p))];

    // What a class can be made with: its constructors, or, with none written, nothing or each stored property in turn
    // (when the base class is plain). Null if the base class could add more.
    private static List<List<string>>? Constructors(string text, Node form)
    {
        var written = ClassMembers(text, form, "constructor").Where(c => c.Children.Count > 1 && c.Children[1].IsSequence)
            .Select(c => ParameterNames(text, c.Children[1], 1)).ToList();
        if (written.Count > 0) return written;
        if (Extends(text, form)) return null;
        var stored = ClassMembers(text, form, "property")
            .Where(p => p.Children.Count >= 3 && p.Children.Skip(3).All(c => c.Kind == NodeKind.List
                && c.Children is [{ Kind: NodeKind.Atom } first, ..] && Word(text, first) == ":meta"))
            .Select(p => Word(text, p.Children[1])).ToList();
        return stored.Count == 0 ? [[]] : [[], stored];
    }

    // The static members of a name. Null if there are none, which may mean an inherited or instance member.
    private static List<List<string>>? Statics(string text, Node form, string member)
    {
        if (Extends(text, form)) return null;
        var found = ClassMembers(text, form, "static")
            .Where(s => s.Children.Count > 2 && Word(text, s.Children[1]) == member && s.Children[2].IsSequence)
            .Select(s => ParameterNames(text, s.Children[2], 0)).ToList();
        return found.Count == 0 ? null : found;
    }
}
