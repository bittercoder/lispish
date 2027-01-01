using System.Reflection;

namespace Lispish;

// The members that a class or reify takes from the interface or base class named in an :implements or :extends clause.
public sealed partial class Completer
{
    private enum MemberKind { Method, Property, Event }

    private sealed record Inherited(
        MemberKind Kind, string Name, IReadOnlyList<(string Name, string Type)> Parameters, string? Returns, bool OfObject = false)
    {
        public string Written => Kind switch
        {
            MemberKind.Property => $"(property {Name} (get [this] body...))",
            MemberKind.Event => $"(event {Name})",
            _ => $"({string.Join(' ', ParameterNames.Prepend(Name + " [this"))}] body...)"
        };

        private IEnumerable<string> ParameterNames => Parameters.Select(p => p.Name);

        public string Types => string.Join(' ', new[]
        {
            string.Join(", ", Parameters.Select(p => $"{p.Name}:{p.Type}")),
            Returns is null or "void" ? "" : $"→ {Returns}"
        }.Where(part => part.Length > 0));
    }

    /// <summary>
    /// How a member of an :implements or :extends clause is written, if the list is one and the cursor is past its name;
    /// null otherwise. Where the member is not one that can be told of, only its parts are.
    /// </summary>
    internal SignatureLine? InheritedSignature(string text, Node list, int cursor)
    {
        if (list is not { Head: { } head, Parent: { } clause } || !IsMemberClause(text, clause)) return null;
        var word = head.TextIn(text);
        // The type of the clause, as (Box Integer) is written, and the members that are no method.
        if (word is "property" or "event" || clause.Children.IndexOf(list) < 2) return null;
        var named = word == "method" ? list.Children.ElementAtOrDefault(1) : head;
        if (named is not { Kind: NodeKind.Atom }) return null;
        var name = named.TextIn(text);
        var written = list.Children.ElementAtOrDefault(list.Children.IndexOf(named) + 1);
        var given = written is { IsSequence: true } ? written.Children.Count - 1 : -1;
        var overloads = InheritedBy(text, clause).Where(m => m.Kind == MemberKind.Method && m.Name == name)
            .OrderBy(m => m.Parameters.Count == given ? 0 : 1).ThenBy(m => m.Parameters.Count).ToList();

        var member = overloads.FirstOrDefault();
        var vector = member is null
            ? "[this parameter...]"
            : $"[{string.Join(' ', member.Parameters.Select(p => p.Name).Prepend("this"))}]";
        var prefix = word == "method" ? "method " : "";
        var label = $"({prefix}{name} {vector} body...)";
        var from = prefix.Length + name.Length + 2;
        var active = cursor <= named.End ? -1 : written is null || cursor <= written.End ? 0 : 1;
        var hint = overloads.Count > 1 ? $"{member!.Types} · {overloads.Count} overloads" : member?.Types;
        return new SignatureLine(label, [(from, from + vector.Length), (from + vector.Length + 1, label.Length - 1)], active,
            hint is { Length: > 0 } ? hint : null) { Start = list.Start };
    }

    // Whether it is an :implements or :extends clause of a class, of reify, or of the members of a record or union.
    private static bool IsMemberClause(string text, Node clause) =>
        clause is { Head: { } head, Parent.Head: { } outer }
        && head.TextIn(text) is ":implements" or ":extends"
        && outer.TextIn(text) is "defclass" or "reify" or ":members";

    /// <summary>The members of the interface of an :implements clause that are not written yet, in words; else null.</summary>
    internal string? StillToImplement(string text, Node clause)
    {
        if (clause.Head is not { } head || text[head.Start..head.End] != ":implements") return null;
        var missing = Missing(text, clause).Select(m => m.Name).Distinct().Order(StringComparer.Ordinal).ToList();
        return missing.Count == 0 ? null : $"still to write: {string.Join(", ", missing)}";
    }

    // What is offered for a member of a clause: at the head of a list, and after the word property or event.
    private Completions? InheritedCompletions(string text, int start, int cursor)
    {
        var chain = CompletionScope.Around(Syntax.Of(text), cursor);
        if (chain.Count < 2 || chain[^1] is not { Kind: NodeKind.List } form) return null;
        var typed = text[start..cursor];
        var atHead = form.Children.Count > 0 ? form.Children[0].Start == start : form.Start == cursor - 1 && start == cursor;
        if (atHead)
        {
            var missing = Missing(text, chain[^2]);
            if (missing.Count == 0) return null;
            var forms = FormHelp.MembersOf(text, chain[^2]).Select(m => m.Head)
                .Concat(missing.Where(m => m.Kind != MemberKind.Method).Select(m => m.Kind == MemberKind.Property ? "property" : "event"));
            return OfferInherited(start, typed, missing.Where(m => m.Kind == MemberKind.Method), m => m.Name, forms);
        }

        if (form is not { Head: { } head, Parent: { } clause } || form.Children.Count < 1) return null;
        MemberKind? kind = text[head.Start..head.End] switch { "property" => MemberKind.Property, "event" => MemberKind.Event, _ => null };
        var naming = form.Children.Count == 1 ? start > head.End : form.Children[1].Start == start;
        return kind is null || !naming ? null : OfferInherited(start, typed, Missing(text, clause).Where(m => m.Kind == kind), m => m.Name, []);
    }

    private static Completions OfferInherited(
        int start, string typed, IEnumerable<Inherited> members, Func<Inherited, string> offered, IEnumerable<string> forms)
    {
        var byName = members.GroupBy(offered).ToDictionary(g => g.Key, g => g.First());
        return Matching(start, typed, byName.Keys.Concat(forms),
            name => byName.TryGetValue(name, out var member) ? member.Written : null,
            name => byName.ContainsKey(name) ? "member" : "member-form",
            // The methods that every object has are the least likely to be wanted.
            name => !byName.TryGetValue(name, out var member) ? 1 : member.OfObject ? 2 : 0) with { Exclusive = true };
    }

    private List<Inherited> Missing(string text, Node clause)
    {
        var members = InheritedBy(text, clause);
        if (members.Count == 0) return members;
        // A member may also be written outside the clause, among those of the class itself.
        var written = clause.Children.Skip(2).Concat(clause.Parent!.Children)
            .Where(m => m.Kind == NodeKind.List && m.Children.Count > 0)
            .Select(m => text[m.Children[0].Start..m.Children[0].End] is "property" or "event" or "method" && m.Children.Count > 1
                ? m.Children[1]
                : m.Children[0])
            .Select(n => text[n.Start..n.End]).ToHashSet();
        return [.. members.Where(m => !written.Contains(m.Name))];
    }

    private List<Inherited> InheritedBy(string text, Node clause)
    {
        if (!IsMemberClause(text, clause) || clause.Children.ElementAtOrDefault(1) is not { } type) return [];
        var word = clause.Head!.TextIn(text);
        // A generic interface may be written (Box Integer) or Box<Integer>.
        var name = (type is { Kind: NodeKind.List, Head: { } generic } ? generic : type).TextIn(text);
        if (InterfaceWritten(text, WithoutArguments(name)) is { } written) return written;
        if (!DotNet.TryFindType(ExpandAlias(name, text), out var found)) return [];
        return word == ":implements" ? found.IsInterface ? Abstract(found) : [] : Overridable(found);
    }

    // The members of a definterface in the text, which need not have been run.
    private List<Inherited>? InterfaceWritten(string text, string name)
    {
        string Word(Node node) => text[node.Start..node.End];
        var form = Syntax.Of(text).Top.FirstOrDefault(n => n.Children is [{ Kind: NodeKind.Atom } head, var named, ..]
            && Word(head) == "definterface" && WithoutArguments(Word(named is { Head: { } generic } ? generic : named)) == name);
        if (form is null) return null;

        var found = new List<Inherited>();
        foreach (var member in form.Children.Skip(2))
        {
            if (member.Children is not [{ Kind: NodeKind.Atom } first, ..] || Word(first).StartsWith(':')) continue;
            switch (Word(first))
            {
                case "static":
                    continue;
                case "property" or "event" when member.Children.Count > 1:
                    var kind = Word(first) == "property" ? MemberKind.Property : MemberKind.Event;
                    found.Add(new(kind, Word(member.Children[1]), [], null));
                    continue;
            }

            if (member.Children is not [_, { IsSequence: true } parameters, ..]) continue;
            var taken = parameters.Children.Skip(1).Select(p => p.Children is [var called, var typed, ..]
                ? (Word(called), Word(typed))
                : (Word(p), "Object")).ToList();
            var returns = member.Children.Count > 2 && member.Children[2].Kind == NodeKind.Atom ? Word(member.Children[2]) : null;
            found.Add(new(MemberKind.Method, Word(first), taken, returns));
        }

        return found;
    }

    // Box of Box<Integer>.
    private static string WithoutArguments(string name) => name.IndexOf('<') is var at and > 0 ? name[..at] : name;

    private static List<Inherited> Abstract(Type type) =>
    [
        .. type.GetInterfaces().Prepend(type).SelectMany(t => Members(t, m => m.IsAbstract && !m.IsStatic))
    ];

    private static List<Inherited> Overridable(Type type) =>
        [.. Members(type, m => m is { IsVirtual: true, IsFinal: false, IsStatic: false } && (m.IsPublic || m.IsFamily) && m.Name != "Finalize")];

    private static IEnumerable<Inherited> Members(Type type, Func<MethodInfo, bool> wanted)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var method in type.GetMethods(flags).Where(m => !m.IsSpecialName && wanted(m)))
            yield return new(MemberKind.Method, method.Name,
                [.. method.GetParameters().Select(p => (p.Name ?? "value", Short(p.ParameterType)))], Short(method.ReturnType),
                method.GetBaseDefinition().DeclaringType == typeof(object));
        foreach (var property in type.GetProperties(flags).Where(p => p.GetIndexParameters().Length == 0 && p.GetAccessors(true).Any(wanted)))
            yield return new(MemberKind.Property, property.Name, [], Short(property.PropertyType));
        foreach (var raised in type.GetEvents(flags).Where(e => e.GetAddMethod(true) is { } add && wanted(add)))
            yield return new(MemberKind.Event, raised.Name, [], null);
    }
}
