using System.Reflection;

namespace Lispish.LanguageServer;

/// <summary>
/// Checks of .NET type and member names written as code. A type is judged only where that needs no code of the user's
/// to be loaded: a type of the <c>System</c> namespaces, which the runtime has, a class that the workspace defines, and a
/// name with no dot that <c>new</c> is given.
/// Any other name might be a type of an assembly that the host loads, or an alias it defines, so it is left alone.
/// </summary>
internal sealed partial class Server
{
    private void DotNetNames(FileInfo file, List<SymbolResolver.Use> uses, SymbolResolver resolver, Spans opaque, Report add)
    {
        bool Hidden(TextRange range) => opaque.Holds(range);

        foreach (var use in uses.Where(u => !u.IsLocal && !u.IsDeclaration && u.Kind == UseKind.Code
                                           && (IsSystemType(u.Name) || IsConstructorDot(u.Name) || IsMadeByName(u))))
        {
            if (Hidden(use.Range) || DefinedHere(file, use.Name) || FrameworkType(use.Name, out _)) continue;
            if (IsConstructorDot(use.Name))
            {
                add(use.Range, $"nothing is named {use.Name}", Warning, "unknown-type",
                    advice: AdviseConstructorDot(use.Name));
                continue;
            }

            // Type.Member is read as a static member, and what follows it is checked with the other chains.
            if (Evaluator.DotParts(use.Name) is { } parts && StaticStart(parts) is var (owner, member)
                && !WrittenAsType(file.Text, use.Range.Start))
            {
                var name = parts[member].Text;
                if (DotNet.StaticMembers(owner, name).Length == 0)
                    add(use.Range, $"'{DotNet.NameOf(owner)}' has no public static member '{name}'", Warning, "unknown-member",
                        advice: Advice.Near(name, DotNet.MemberHint(owner, name, true).Near));
            }
            else
                add(use.Range, $"'{use.Name}' is not a .NET type", Warning, "unknown-type", advice: AdviseType(use.Name));
        }

        // A name with no dot that new is given is a type of System's, an imported one or the program's, and nothing else.
        bool IsMadeByName(SymbolResolver.Use use) =>
            use.Name.IndexOfAny(['.', '/', ':', '<']) < 0
            && file.Text.AsSpan(0, use.Range.Start).TrimEnd().EndsWith("(new")
            && !_workspace.Files.Any(f => f.Named(use.Name).Any())
            && Session?.TryLookup(use.Name, out _) != true
            && !DotNet.TryFindWritten(use.Name, out _)
            && !Evaluator.IsAliasWithoutRunning(use.Name, Session)
            && Evaluator.TypeWithoutRunning(new Symbol(use.Name), Session) is null
            && !ImportedNames(file.Text, Syntax.Of(file.Text).Top).Contains(use.Name);

        // (Type.) is how Clojure makes an object.
        bool IsConstructorDot(string name) =>
            name is [.., not '.', '.'] && !DefinedHere(file, name)
            && DotNet.TryFindType(name[..^1], out _);

        // A short name with a dot after it is not a use of anything, so the calls are looked at for those of imports.
        if (file.Text.Contains(".", StringComparison.Ordinal))
        {
            var nodes = Syntax.Of(file.Text).Top;
            var imported = ImportedNames(file.Text, nodes).ToHashSet(StringComparer.Ordinal);
            if (imported.Count > 0) ImportedConstructors(nodes);

            void ImportedConstructors(List<Node> within)
            {
                foreach (var node in within)
                {
                    if (node is { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } head, ..] }
                        && Word(file.Text, head) is [.., not '.', '.'] name && imported.Contains(name[..^1])
                        && !Hidden(new TextRange(head.Start, head.End)))
                        add(new TextRange(head.Start, head.End), $"nothing is named {name}", Warning, "unknown-type",
                            advice: AdviseConstructorDot(name));
                    ImportedConstructors(node.Children);
                }
            }
        }

        foreach (var qualified in resolver.QualifiedNames)
        {
            if (Hidden(qualified.Range)) continue;
            var member = qualified.Member.Contains('<') ? qualified.Member[..qualified.Member.IndexOf('<')] : qualified.Member;
            if (IsSystemType(qualified.Type) && !DefinedHere(file, qualified.Type))
            {
                if (!FrameworkType(qualified.Type, out var type))
                    add(qualified.Range, $"'{qualified.Type}' is not a .NET type", Warning, "unknown-type",
                        advice: AdviseType(qualified.Type));
                else if (!type.ContainsGenericParameters && DotNet.StaticMembers(type, member).Length == 0)
                    add(qualified.Range, $"'{qualified.Type}' has no public static member '{member}'", Warning, "unknown-member",
                        advice: Advice.Near(member, DotNet.MemberHint(type, member, true).Near));
            }
            else if (ClassOf(file, qualified.Type) is { } statics && !statics.Contains(member)
                     && DotNet.StaticMembers(typeof(object), member).Length == 0)
                add(qualified.Range, $"'{qualified.Type}' has no static member '{member}'", Warning, "unknown-member",
                    advice: Advice.Near(member, Suggest.Similar(member, statics)));
        }
    }

    private static bool WrittenAsType(string text, int at)
    {
        var before = text.AsSpan(0, Math.Min(at, text.Length)).TrimEnd();
        return before.EndsWith("(new") || before.EndsWith(":type") || before.EndsWith(":returns");
    }

    // The type that the longest start of a dotted name is, and the part after it, which names its static member.
    private static (Type Type, int Member)? StaticStart(IReadOnlyList<(string Text, bool Safe)> parts)
    {
        for (var member = parts.Count - 1; member >= 1; member--)
        {
            var name = string.Join('.', parts.Take(member).Select(p => p.Text));
            if (IsSystemType(name) && FrameworkType(name, out var type) && !type.ContainsGenericParameters)
                return (type, member);
        }

        return null;
    }

    // A written type of the System namespaces, which the runtime itself provides.
    private static bool IsSystemType(string name) =>
        (name.StartsWith("System.", StringComparison.Ordinal)) && !name.Contains('<') && !name.Contains(':') && name.Length > 7;

    // An attribute may be written without Attribute on the end.
    private static bool FrameworkType(string name, out Type type) =>
        DotNet.TryFindType(name, out type) || DotNet.TryFindType(name + "Attribute", out type);

    // Whether a document defines something of that name, which would stand in the way of a framework type of it.
    private bool DefinedHere(FileInfo file, string name) =>
        file.Named(name).Any() || _crossFile.OriginOf(file, name) is not null;

    private static Advice AdviseConstructorDot(string name) =>
        new(Evaluator.ConstructorDotHint(name), (text, range) =>
            range.Start > 0 && text[range.Start - 1] == '('
                ? [new DocumentFix($"Write new {name[..^1]}", Confidence.Likely,
                    [(range.Start, range.End, $"new {name[..^1]}")])]
                : []);

    // A class of another file by the name that this one has for it; null if there is none, or it extends another.
    private (FileInfo File, SourceLists Source, Members Members)? ClassIn(FileInfo file, string name)
    {
        if (_crossFile.OriginOf(file, name) is not { } origin || origin.File.Uri == file.Uri
            || ClassForm(file, name, new()) is not var (text, node) || Extends(text, node)) return null;
        var source = new SourceLists(text);
        return source.At(node.Start) is { } form ? (origin.File, source, MembersOf(form)) : null;
    }

    // The static members of a class that a name means, if it is one defclass without a base class that could add more.
    private HashSet<string>? ClassOf(FileInfo file, string name)
    {
        var syntaxOf = new Dictionary<string, Syntax>();
        if (ClassForm(file, name, syntaxOf) is not { } owner || Extends(owner.Text, owner.Form)) return null;
        return [.. ClassMembers(owner.Text, owner.Form, "static").Where(s => s.Children.Count > 1).Select(s => Word(owner.Text, s.Children[1]))];
    }
}
