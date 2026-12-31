using System.Reflection;

namespace Lispish;

// Completing a.B.C, which stands for members one after another. Nothing is run: the type of each part is found from what
// the part is declared to be, from the root, which is a variable or a static member, to the one before the cursor.
public sealed partial class Completer
{
    private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.Instance;
    private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;
    private const int MaxDepth = 8;

    // A part without the ? that passes nil along, which is written after it.
    private static string Bare(string part) => part.EndsWith('?') ? part[..^1] : part;

    // The parts of a dotted name, each as it is written. The dots inside a generic type's
    // arguments are not looked at. Null if a part has nothing in it, except that the last may, as it is being typed.
    private static List<string>? Parts(string name, bool lastMayBeEmpty)
    {
        var parts = new List<string>();
        var start = 0;
        var depth = 0;
        for (var i = 0; i <= name.Length; i++)
        {
            if (i < name.Length && name[i] == '<') depth++;
            else if (i < name.Length && name[i] == '>') depth--;
            else if (i == name.Length || name[i] == '.' && depth == 0)
            {
                if (i == name.Length && depth != 0) return null;
                var part = name[start..i];
                if (part.Length == 0 && !(lastMayBeEmpty && i == name.Length)) return null;
                parts.Add(part);
                start = i + 1;
            }
        }

        return parts;
    }

    // The members that a dotted name being typed could go on to, from the type of what is before the last dot.
    private Completions? Chain(string text, int start, int cursor, string token)
    {
        var name = token.TrimStart('?');
        // Type:Member.A.B: what follows the colon is a chain from a static member.
        var colon = name.IndexOf(':');
        if (colon > 0) return name.IndexOf(':', colon + 1) < 0 ? ColonChain(text, start, token, name, colon) : null;
        if (name.IndexOf('.') < 0 || colon >= 0) return null;
        if (Parts(name, lastMayBeEmpty: true) is not { Count: > 1 } parts) return null;

        var typed = parts[^1];
        var before = parts[..^1];
        var from = start + token.Length - typed.Length;
        if (TypeOfChain(before, text, cursor, 0) is { } type)
        {
            var members = InstanceMembers(type).GroupBy(m => m.Name).Select(g => g.First()).ToDictionary(m => m.Name);
            return Matching(from, typed, members.Keys, name => members[name].Detail, _ => "member") with { Exclusive = true };
        }

        // The name of a type, so its static members and the types inside it.
        if (!DotNet.TryFindType(ExpandAlias(string.Join('.', before), text), out var named)
            || named.ContainsGenericParameters)
            return null;

        var statics = DotNet.StaticMemberNames(named).ToHashSet();
        var nested = named.GetNestedTypes(BindingFlags.Public).Select(t => t.Name).Where(n => !statics.Contains(n)).ToHashSet();
        return Matching(from, typed, statics.Concat(nested), kind: n => nested.Contains(n) ? "type" : "member") with { Exclusive = true };
    }

    // What can follow the parts after the member in Type:Member.A.B, where the last is being typed. Null if there is only
    // the member, which is completed from the type's static members.
    private Completions? ColonChain(string text, int start, string token, string name, int colon)
    {
        if (Parts(name[(colon + 1)..], lastMayBeEmpty: true) is not { Count: > 1 } parts) return null;

        var typed = parts[^1];
        if (TypeOfName(name[..colon] + ":" + string.Join('.', parts[..^1]), text, 0, 0) is not { } type) return null;

        var members = InstanceMembers(type).GroupBy(m => m.Name).Select(g => g.First()).ToDictionary(m => m.Name);
        return Matching(start + token.Length - typed.Length, typed, members.Keys, name => members[name].Detail, _ => "member") with { Exclusive = true };
    }

    /// <summary>The type of what a dotted name gives, or null if it cannot be told without running it.</summary>
    private Type? TypeOfChain(List<string> parts, string text, int cursor, int depth)
    {
        if (depth > MaxDepth) return null;
        if (TypeOfVariable(Bare(parts[0]), text, cursor, depth) is { } root) return Walk(root, parts.Skip(1));

        // A static member of the longest start of the name that is a type, and then what follows it. A type is not nil, so
        // none of its parts is followed by a ?.
        for (var member = parts.Count - 1; member >= 1; member--)
        {
            if (parts.Take(member).Any(part => part.EndsWith('?'))) continue;
            if (!DotNet.TryFindType(ExpandAlias(string.Join('.', parts.Take(member)), text), out var type)) continue;
            return StaticMemberType(type, Bare(parts[member])) is { } first ? Walk(first, parts.Skip(member + 1)) : null;
        }

        return null;
    }

    private static Type? Walk(Type type, IEnumerable<string> names)
    {
        Type? current = type;
        foreach (var written in names)
        {
            var name = Bare(written);
            current = current is null ? null : InstanceMembers(current).FirstOrDefault(m => m.Name == name && m.Type is not null).Type;
            if (current is null) return null;
        }

        return current;
    }

    // The .NET type that a type as written is carried by, or null where that says nothing of its members.
    private Type? MatchedType(string text, Node written)
    {
        try
        {
            var type = Parser.ParseAll(text[written.Start..Math.Min(written.End, text.Length)]) is [var one]
                ? Mismatch.Held(TypeSyntax.Read(one))
                : null;
            if (type is not NamedType named) return null;
            var carrier = BuiltInType.All.GetValueOrDefault(named.Name)?.Carrier
                          ?? (DotNet.TryFindType(ExpandAlias(named.Name, text), out var found) ? found : null);
            return Usable(carrier) && carrier != typeof(object) ? carrier : null;
        }
        catch (Exception e) when (e is ParseException or EvalException)
        {
            return null;
        }
    }

    // What a name is, if it is a variable: a local of the forms around the cursor, then what the text defines, then what
    // the session has.
    private Type? TypeOfVariable(string name, string text, int cursor, int depth)
    {
        var syntax = Syntax.Of(text);
        string Word(Node node) => text[node.Start..Math.Min(node.End, text.Length)];

        // A test of a name says nothing of another that is bound by it nearer the cursor.
        int? BoundAt(int offset) => CompletionScope.Locals(text, syntax, offset, -1, Forms)
            .Where(l => l.Name == name).Select(l => (int?)l.At.Start).FirstOrDefault();

        foreach (var (type, asked) in Narrowing.At(text, syntax, cursor, name))
            if (BoundAt(asked.Start) == BoundAt(cursor) && MatchedType(text, type) is { } matched)
                return matched;

        foreach (var form in CompletionScope.Around(syntax, cursor).AsEnumerable().Reverse())
        {
            if (form.Children is not [{ Kind: NodeKind.Atom } head, { IsSequence: true } bindings, ..]
                || Evaluator.Unprefixed(Word(head)) is not ("let" or "if-let" or "when-let"))
                continue;

            Node? init = null;
            for (var i = 0; i + 1 < bindings.Children.Count; i += 2)
                if (bindings.Children[i] is { Kind: NodeKind.Atom } bound && Word(bound) == name && bound.End <= cursor
                    && bindings.Children[i + 1].End <= cursor)
                    init = bindings.Children[i + 1];
            if (init is not null) return TypeOfNode(init, text, cursor, depth + 1);
        }

        foreach (var top in syntax.Top)
            if (top.Kind == NodeKind.List && top.End <= cursor && top.Children is [{ Kind: NodeKind.Atom } definer, var target, { } value, ..]
                && IsValueDefinition(Evaluator.Unprefixed(Word(definer)))
                && TextDefinition.DefName(text, Word(definer), target) is { Kind: NodeKind.Atom } defined && Word(defined) == name)
                return TypeOfNode(value, text, cursor, depth + 1);

        return evaluator.TryGlobalValue(name, out var global) && DotNet.Natural(global) is { } natural and not SExprBase
            ? natural.GetType()
            : null;
    }

    // define-async gives its name a task or a function, so says nothing of a type.
    private static bool IsValueDefinition(string head) => DefinitionHeads.IsDefine(head) && !DefinitionHeads.IsAsync(head);

    // The type of an expression, as far as it can be told from how it is written.
    private Type? TypeOfNode(Node node, string text, int cursor, int depth)
    {
        if (depth > MaxDepth) return null;
        string Word(Node n) => text[n.Start..Math.Min(n.End, text.Length)];
        switch (node.Kind)
        {
            case NodeKind.String:
                return typeof(string);
            case NodeKind.Atom:
                var word = Word(node);
                if (word is "true" or "false") return typeof(bool);
                if (word.Length > 0 && (char.IsAsciiDigit(word[0]) || word[0] == '-' && word.Length > 1 && char.IsAsciiDigit(word[1])))
                    return word.Contains('.') ? typeof(double) : typeof(long);
                return TypeOfName(word, text, cursor, depth);
            case NodeKind.List when node.Children is [{ Kind: NodeKind.Atom } head, ..]:
                var call = Evaluator.Unprefixed(Word(head));
                var rest = node.Children;
                if (call == "$") return typeof(string);
                if (call == "new" && rest.Count > 1 && rest[1].Kind == NodeKind.Atom)
                    return DotNet.TryFindType(ExpandAlias(Word(rest[1]), text), out var made) ? made : null;
                if (call is "cast" or "as" && rest.Count > 1 && rest[1].Kind == NodeKind.Atom)
                    return DotNet.TryFindType(ExpandAlias(Word(rest[1]), text), out var cast) ? cast : null;
                if (call.Length > 1 && call[0] == '.' && rest.Count > 1 && TypeOfNode(rest[1], text, cursor, depth + 1) is { } owner)
                    return Walk(owner, [call[1..]]);
                return TypeOfName(call, text, cursor, depth);
            default:
                return null;
        }
    }

    // The type of a name written as an expression: a variable, Type:Member, or a dotted chain, with or without a ?.
    private Type? TypeOfName(string written, string text, int cursor, int depth)
    {
        var name = written.TrimStart('?');
        var colon = name.IndexOf(':');
        if (colon > 0)
        {
            var rest = name[(colon + 1)..];
            if (!DotNet.TryFindType(ExpandAlias(name[..colon], text), out var type) || rest.Contains(':')
                || Parts(rest, lastMayBeEmpty: false) is not { } chain)
                return null;
            return StaticMemberType(type, Bare(chain[0])) is { } first ? Walk(first, chain.Skip(1)) : null;
        }

        return Parts(name, lastMayBeEmpty: false) is { } parts ? TypeOfChain(parts, text, cursor, depth + 1) is { } found ? found : null : null;
    }

    // What a static property, field or method of the type gives. A nested type is not a value, so gives nothing.
    private static Type? StaticMemberType(Type type, string name)
    {
        if (type.ContainsGenericParameters) return null;
        foreach (var member in DotNet.StaticMembers(type, name))
        {
            // A method that takes arguments gives nothing until it is called, so there is nothing to go on from.
            var given = member switch
            {
                FieldInfo field => field.FieldType,
                PropertyInfo property when property.GetIndexParameters().Length == 0 => property.PropertyType,
                MethodInfo { IsSpecialName: false } method when DotNet.TakesNothing(method) => method.ReturnType,
                _ => null
            };
            if (Usable(given)) return given;
        }

        return null;
    }

    private static bool Usable(Type? type) => type is not null && type != typeof(void) && !type.ContainsGenericParameters && !type.IsByRef && !type.IsPointer;

    // The properties, fields and methods that an object of the type has, each with what it gives.
    private static IEnumerable<(string Name, Type? Type, string Detail)> InstanceMembers(Type type)
    {
        IEnumerable<Type> sources = type.IsInterface ? [type, .. type.GetInterfaces(), typeof(object)] : [type];
        foreach (var member in sources.SelectMany(t => DotNet.MembersOf(t, InstanceFlags)))
        {
            Type? given;
            string detail;
            switch (member)
            {
                case FieldInfo field:
                    (given, detail) = (field.FieldType, Short(field.FieldType));
                    break;
                case PropertyInfo property when property.GetIndexParameters().Length == 0:
                    (given, detail) = (property.PropertyType, Short(property.PropertyType));
                    break;
                case MethodInfo { IsSpecialName: false } method:
                    given = Usable(method.ReturnType) && DotNet.TakesNothing(method) ? method.ReturnType : null;
                    detail = $"({string.Join(", ", method.GetParameters().Select(p => Short(p.ParameterType)))}) -> {Short(method.ReturnType)}";
                    break;
                default:
                    continue;
            }

            yield return (member.Name, Usable(given) ? given : null, detail);
        }
    }

    private static string Short(Type type) => type == typeof(void) ? "void"
        : type.IsArray ? Short(type.GetElementType()!) + "[]"
        : type.IsGenericType && type.Name.IndexOf('`') is > 0 and var tick ? $"{type.Name[..tick]}<{string.Join(", ", type.GetGenericArguments().Select(Short))}>"
        : type.Name;

    // Whether a string has its closing quote, which a string that is still being typed does not.
    private static bool Terminated(string text, Node str)
    {
        if (str.End - str.Start < 2 || text[str.End - 1] != '"') return false;
        var slashes = 0;
        for (var i = str.End - 2; i > str.Start && text[i] == '\\'; i--) slashes++;
        return slashes % 2 == 0;
    }

    // Inside the braces of a $ template, where it is being written, the text with all that is not the expression made
    // blank, so that the expression is where it was written, among the names around it. Null if the cursor is not in the
    // braces of a template, and an empty string if it is where no name is, as in a width or a format.
    internal static string? InTemplate(string text, int cursor)
    {
        if (cursor == 0 || cursor > text.Length) return null;
        var syntax = Syntax.Of(text);
        var level = syntax.Top;
        Node? inside = null;
        while (true)
        {
            var next = level.FirstOrDefault(n => n.Start < cursor
                && (cursor < n.End || cursor == n.End && (n.Kind == NodeKind.String ? !Terminated(text, n) : !n.Closed)));
            if (next is null) break;
            if (next.Kind == NodeKind.String) { inside = next; break; }
            level = next.Children;
        }

        if (inside?.Parent is not { } owner) return null;
        var at = owner.Children.IndexOf(inside);
        if (at < 1 || owner.Children[at - 1] is not { Kind: NodeKind.Atom } marker || text[marker.Start..marker.End] != "$") return null;

        var open = -1;
        for (var i = inside.Start + 1; i < cursor; i++)
        {
            var c = text[i];
            if (open < 0)
            {
                if (c == '{' && i + 1 < cursor && text[i + 1] == '{') i++;
                else if (c == '{' && i + 1 <= cursor) open = i + 1;
                else if (c == '}' && i + 1 < cursor && text[i + 1] == '}') i++;
            }
            else if (c == '}')
            {
                open = -1;
            }
        }

        if (open < 0 || open > cursor) return null;

        // A width or a format follows the expression, after a , or : that is not inside brackets.
        var depth = 0;
        for (var i = open; i < cursor; i++)
        {
            depth += text[i] switch { '(' => 1, ')' => -1, _ => 0 };
            if (depth == 0 && text[i] is ',' or ':') return "";
        }

        return text[..inside.Start] + new string(' ', open - inside.Start) + text[open..cursor];
    }

    /// <summary>
    /// The overloads of the .NET method that the head of a call names, each as its parameters written name:Type, fewest
    /// first, and how many of the call's arguments are the object rather than parameters. Null if the head names no method.
    /// </summary>
    internal (string Name, List<List<string>> Overloads, int Skip)? MethodsNamed(string word, string text, int cursor, Node call)
    {
        var name = word.TrimStart('?');
        var colon = name.IndexOf(':');
        IEnumerable<MethodInfo> found = [];
        var member = "";
        var skip = 0;
        if (colon > 0)
        {
            member = name[(colon + 1)..];
            if (Parts(member, lastMayBeEmpty: false) is { Count: > 1 } chain)
            {
                // Type:Member.A.Method: the method is the last part, of what the parts before it give.
                member = chain[^1];
                if (TypeOfName(name[..colon] + ":" + string.Join('.', chain[..^1]), text, cursor, 0) is { } given)
                    found = Methods(given, member, isStatic: false);
            }
            else if (DotNet.TryFindType(ExpandAlias(name[..colon], text), out var type)) found = Methods(type, member, isStatic: true);
        }
        else if (name.Length > 1 && name[0] == '.')
        {
            (member, skip) = (name[1..], 1);
            if (call.Children.Count > 1 && TypeOfNode(call.Children[1], text, cursor, 0) is { } owner) found = Methods(owner, member, isStatic: false);
        }
        else if (Parts(name, lastMayBeEmpty: false) is { Count: > 1 } parts)
        {
            member = parts[^1];
            var before = parts[..^1];
            if (TypeOfChain(before, text, cursor, 0) is { } value) found = Methods(value, member, isStatic: false);
            else if (!before.Any(part => part.EndsWith('?'))
                && DotNet.TryFindType(ExpandAlias(string.Join('.', before), text), out var named))
                found = Methods(named, member, isStatic: true);
        }

        var overloads = found
            .Select(m => m.GetParameters().Select(p => (p.GetCustomAttribute<ParamArrayAttribute>() is null ? "" : "& ") + $"{p.Name}:{Short(p.ParameterType)}").ToList())
            .DistinctBy(p => string.Join(' ', p))
            .OrderBy(p => p.Count).ThenBy(p => string.Join(' ', p), StringComparer.Ordinal)
            .ToList();
        return overloads.Count == 0 ? null : (member, overloads, skip);
    }

    private static IEnumerable<MethodInfo> Methods(Type type, string name, bool isStatic)
    {
        if (type.ContainsGenericParameters) return [];
        IEnumerable<Type> sources = type.IsInterface && !isStatic ? [type, .. type.GetInterfaces(), typeof(object)] : [type];
        return sources.SelectMany(t => DotNet.MembersOf(t, isStatic ? StaticFlags : InstanceFlags)).OfType<MethodInfo>()
            .Where(m => m.Name == name && !m.IsSpecialName);
    }
}
