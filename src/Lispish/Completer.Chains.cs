using System.Reflection;
using System.Text;
using Lispish.LanguageServer;

namespace Lispish;

// Completing a.B.C, which stands for members one after another. Nothing is run: the type of each part is found from what
// the part is declared to be, from the root, which is a variable or a static member, to the one before the cursor.
public sealed partial class Completer
{
    private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.Instance;
    private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;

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
        if (TypeOfChain(before, text, cursor) is { } type)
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
        if (TypeOfWritten(name[..colon] + ":" + string.Join('.', parts[..^1]), text, start) is not { } type) return null;

        var members = InstanceMembers(type).GroupBy(m => m.Name).Select(g => g.First()).ToDictionary(m => m.Name);
        return Matching(start + token.Length - typed.Length, typed, members.Keys, name => members[name].Detail, _ => "member") with { Exclusive = true };
    }

    /// <summary>The type of what a dotted name gives, or null if it cannot be told without running it.</summary>
    private Type? TypeOfChain(List<string> parts, string text, int cursor) =>
        TypeOfVariable(Bare(parts[0]), text, cursor) is { } root ? Walk(root, parts.Skip(1))
        : parts.Count > 1 ? TypeOfWritten(string.Join('.', parts), text, cursor)
        : null;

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

    // What a name is, if it is a variable: what inference works out for it where the cursor is, from the text around it,
    // or else what the session has.
    private Type? TypeOfVariable(string name, string text, int cursor) => TypeOfWritten(name, text, cursor);

    // The .NET type of an expression written where the cursor is, or null if it cannot be told without running it.
    private Type? TypeOfWritten(string expression, string text, int cursor)
    {
        var at = Math.Min(cursor, text.Length);
        while (at > 0 && !Highlighter.EndsName(text, at - 1)) at--;
        // In a do, so that a literal is found where it is written as a name or call is.
        var (closed, offset) = Closed(text, at, cursor, $"(do {expression})");
        return new Checker(() => evaluator).TypeAt(closed, offset, Foreign) is { } found ? ClrType(found.Type) : null;
    }

    // The text with an expression in place of what is being typed. What follows the cursor is kept if the text then
    // parses, and otherwise the forms that are open before it are closed.
    private static (string Text, int Offset) Closed(string text, int at, int cursor, string expression)
    {
        var after = Math.Min(cursor, text.Length);
        while (after < text.Length && !Highlighter.EndsName(text, after)) after++;
        var before = text[..at] + " ";
        var whole = before + expression + text[after..];
        if (HalfWritten.Of(whole).IsWhole) return (whole, before.Length);

        var written = before + expression;
        var open = new Stack<string>();
        var level = Syntax.OfPiece(written).Top;
        while (level is [.., { IsContainer: true, Closed: false } node])
        {
            var bracket = written[written.IndexOfAny(['(', '[', '{'], node.Start)];
            // A map that is half written may have a key with no value.
            open.Push(bracket == '(' ? ")" : bracket == '[' ? "]" : node.Children.Count % 2 == 0 ? "}" : " nil}");
            level = node.Children;
        }

        return (written + string.Concat(open), before.Length);
    }

    private static Type? ClrType(TypeExpr type) => TypeSubstitution.WithoutNil(type) switch
    {
        DotNetType held => held.Type,
        // .NET is given a lazy sequence as it is given any other.
        NamedType { Name: "LazySeq" } => typeof(System.Collections.IEnumerable),
        NamedType named => BuiltInType.Named(named.Name) is { } own
            ? own.Carrier is { } carrier && carrier != typeof(object) && carrier != typeof(void) ? carrier : null
            : DotNet.TryFindType(named.Name, out var found) && Usable(found) ? found : null,
        _ => null
    };

    private static Inferred? Given(Type? type) => type is null ? null : new(new DotNetType(type));

    // The type of an expression as if it were written in place of a form, which keeps the names that the form sees.
    internal TypeExpr? TypeInPlaceOf(string text, Node form, string expression)
    {
        var question = (text, form.Start, expression);
        if (Asked?.TryGetValue(question, out var known) == true) return known;
        var found = AskTypeInPlaceOf(text, form, expression);
        if (Asked is not null) Asked[question] = found;
        return found;
    }

    // What has been asked and found, where a host asks the same more than once.
    internal Dictionary<(string Text, int At, string Expression), TypeExpr?>? Asked { get; init; }

    private TypeExpr? AskTypeInPlaceOf(string text, Node form, string expression)
    {
        var without = text[..form.Start] + (form.Closed ? text[form.End..] : "");
        var (closed, offset) = Closed(without, form.Start, form.Start, $"(do {expression})");
        var checker = new Checker(() => evaluator);
        // .NET is asked only where Lispish has no type, as it loses types such as Integer.
        return checker.TypeAt(closed, offset)?.Type is { } own && !own.Equals(TypeExpr.Any)
            ? own
            : checker.TypeAt(closed, offset, Foreign)?.Type;
    }

    // What only .NET can say of an expression, which checks do not ask, as what it gives is converted as it comes back.
    private Inferred? Foreign(SExprBase code, string text, Inference inference, Func<string, Inferred?> named)
    {
        switch (code)
        {
            case Symbol symbol:
                return Given(TypeOfSymbol(symbol, text, named));
            case List { IsEmpty: false, First: Symbol head } call:
                var word = Evaluator.Unprefixed(head.Name);
                var arguments = call.Rest.ToArray();
                if (word == "$") return Given(typeof(string));
                if (word is "new" or "cast" or "as" && arguments is [Symbol type, ..])
                {
                    var name = ExpandAlias(type.Name, text);
                    return DotNet.TryFindType(name, out var made) ? Given(made)
                        : word != "new" && BuiltInType.Converted(name) is { } own ? Given(own) : null;
                }
                if (word.Length > 1 && word[0] == '.' && arguments.Length > 0)
                    return inference.TypeOf(arguments[0]) is { } owner && ClrType(owner.Type) is { } held
                        ? Given(Walk(held, [word[1..]]))
                        : null;
                return head.Package is not null || head.Name.Contains('.') || head.Name.Contains(':')
                    ? Given(TypeOfSymbol(head, text, named))
                    : null;
            default:
                return null;
        }
    }

    // What Type:Member, a dotted chain or a name of the session gives.
    private Type? TypeOfSymbol(Symbol symbol, string text, Func<string, Inferred?> named)
    {
        var name = (symbol.Package is null ? symbol.Name : symbol.Package + ":" + symbol.Name).TrimStart('?');
        var colon = name.IndexOf(':');
        if (colon > 0)
        {
            var rest = name[(colon + 1)..];
            if (!DotNet.TryFindType(ExpandAlias(name[..colon], text), out var type) || rest.Contains(':')
                || Parts(rest, lastMayBeEmpty: false) is not { } chain)
                return null;
            return StaticMemberType(type, Bare(chain[0])) is { } first ? Walk(first, chain.Skip(1)) : null;
        }

        if (Parts(name, lastMayBeEmpty: false) is not { } parts) return null;
        var root = Bare(parts[0]);
        var bound = named(root);
        if (bound is not null && ClrType(bound.Type) is { } held) return Walk(held, parts.Skip(1));
        // An alias is declared too, and nothing is known of it as a value: it is left to be read as a type's name.
        if (bound is null && evaluator.TryGlobalValue(root, out var global)
            && DotNet.Natural(global) is { } natural and not SExprBase)
            return Walk(natural.GetType(), parts.Skip(1));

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

    private static string? StaticDetail(Type type, string name) =>
        DotNet.StaticMembers(type, name).Select(member => member switch
        {
            FieldInfo field => Short(field.FieldType),
            PropertyInfo property => Short(property.PropertyType),
            MethodInfo method => MethodDetail(method),
            _ => null
        }).FirstOrDefault();

    private static string MethodDetail(MethodInfo method) =>
        $"({string.Join(", ", method.GetParameters().Select(p => Short(p.ParameterType)))}) -> {Short(method.ReturnType)}";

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
                    detail = MethodDetail(method);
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
    /// The overloads of the .NET method that the head of a call names, each as its parameters written name:Type, those that can take
    /// the arguments written first, and how many of the call's arguments are the object rather than parameters. Null if the head names no method.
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
                if (TypeOfWritten(name[..colon] + ":" + string.Join('.', chain[..^1]), text, cursor) is { } given)
                    found = Methods(given, member, isStatic: false);
            }
            else if (DotNet.TryFindType(ExpandAlias(name[..colon], text), out var type)) found = Methods(type, member, isStatic: true);
        }
        else if (name.Length > 1 && name[0] == '.')
        {
            (member, skip) = (name[1..], 1);
            if (call.Children.Count > 1 && TypeOfWritten(text[call.Children[1].Start..Math.Min(call.Children[1].End, text.Length)], text, cursor) is { } owner) found = Methods(owner, member, isStatic: false);
        }
        else if (Parts(name, lastMayBeEmpty: false) is { Count: > 1 } parts)
        {
            member = parts[^1];
            var before = parts[..^1];
            if (TypeOfChain(before, text, cursor) is { } value) found = Methods(value, member, isStatic: false);
            else if (!before.Any(part => part.EndsWith('?'))
                && DotNet.TryFindType(ExpandAlias(string.Join('.', before), text), out var named))
                found = Methods(named, member, isStatic: true);
        }

        if (!found.Any()) return null;

        var form = call;
        var arguments = call.Children.Skip(1).Where(c => c.End < cursor).Select(c => text[c.Start..c.End]).ToList();
        if (SignatureHelper.Threaded(text, call) is var (thread, piped, first))
        {
            form = thread;
            arguments.Insert(first ? 0 : arguments.Count, piped);
        }

        var written = arguments.Skip(skip).Select(a => ClrType(TypeInPlaceOf(text, form, a) ?? TypeExpr.Any)).ToList();
        var overloads = found
            .Select(m => (Fits: CanTake(m.GetParameters(), written), Written: m.GetParameters()
                .Select(p => (p.GetCustomAttribute<ParamArrayAttribute>() is null ? "" : "& ") + $"{p.Name}:{Short(p.ParameterType)}")
                .ToList()))
            .DistinctBy(p => string.Join(' ', p.Written))
            .OrderByDescending(p => p.Fits)
            .ThenBy(p => p.Written.Count).ThenBy(p => string.Join(' ', p.Written), StringComparer.Ordinal)
            .Select(p => p.Written)
            .ToList();
        return overloads.Count == 0 ? null : (member, overloads, skip);
    }

    // Whether the arguments already written can be of the parameters. Only a number, string or boolean given where
    // another of those is taken says that they cannot, as much else is converted.
    private static bool CanTake(ParameterInfo[] parameters, IReadOnlyList<Type?> given)
    {
        var rest = parameters is [.., var last] && last.GetCustomAttribute<ParamArrayAttribute>() is not null
            ? last.ParameterType.GetElementType()
            : null;
        for (var i = 0; i < given.Count; i++)
        {
            var wanted = rest is not null && i >= parameters.Length - 1 ? rest
                : i < parameters.Length ? parameters[i].ParameterType
                : null;
            if (wanted is null) return false;
            if (given[i] is { } held && Scalar(held) is { } from && Scalar(Nullable.GetUnderlyingType(wanted) ?? wanted) is { } to
                && from != to && !(from == "whole" && to is "real" or "decimal"))
                return false;
        }

        return true;

        static string? Scalar(Type type) =>
            type == typeof(string) || type == typeof(char) ? "text"
            : type == typeof(bool) ? "truth"
            : type == typeof(float) || type == typeof(double) ? "real"
            : type == typeof(decimal) ? "decimal"
            : type.IsPrimitive && type != typeof(IntPtr) && type != typeof(UIntPtr) || type == typeof(System.Numerics.BigInteger) ? "whole"
            : null;
    }

    internal static IEnumerable<MethodInfo> Methods(Type type, string name, bool isStatic)
    {
        if (type.ContainsGenericParameters) return [];
        IEnumerable<Type> sources = type.IsInterface && !isStatic ? [type, .. type.GetInterfaces(), typeof(object)] : [type];
        return sources.SelectMany(t => DotNet.MembersOf(t, isStatic ? StaticFlags : InstanceFlags)).OfType<MethodInfo>()
            .Where(m => m.Name == name && !m.IsSpecialName);
    }
}
