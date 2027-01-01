using System.Reflection;

namespace Lispish.LanguageServer;

// What a member of an :implements or :extends clause is to give, as the interface or base class says.
internal sealed partial class Server
{
    // Parameters is how many a method takes besides this, or null for a property. Own is whether the file itself wrote
    // the type. Expand gives the full name of a .NET type from the one that is written. From is object where the member
    // is one that no clause names.
    private (SExprBase Type, bool Own, SExprBase From)? InheritedResult(FileInfo file, SourceLists source, SExprBase from,
        string name, int? parameters, Func<SExprBase, string> expand, int depth = 0)
    {
        var declared = from.ToSyntax();
        var slash = declared.LastIndexOf('/');
        if (depth < 8)
            foreach (var (form, own) in ListsWithin(file, source))
            {
                if (form is not { Count: > 2, First: Symbol { Name: "definterface" or "defclass" } } || form[1] is not Symbol named
                    || named.Name != declared[(slash + 1)..] || slash > 0 && own)
                    continue;
                var members = MembersOf(form);
                if (parameters is null)
                {
                    if (members.Properties.TryGetValue(name, out var property)) return (property, own, from);
                }
                else
                {
                    var found = members.All.Where(m => m.Name == name
                        && m.Parameters.Count - (m.HasSelf ? 1 : 0) == parameters).ToList();
                    if (found.Count > 0)
                        return found.Count == 1 && found[0].Returns is { } returns ? (returns, own, from) : null;
                }

                foreach (var clause in form.Skip(2).OfType<List>())
                    if (clause is { Count: > 1, First: KeywordValue { Name: "extends" or "implements" } }
                        && InheritedResult(file, source, clause[1], name, parameters, expand, depth + 1) is { } further)
                        return further;
                // A class with no base class of its own is an object.
                return DotNetResult(typeof(object), name, parameters) is { } inherited
                    ? (inherited, false, new Symbol("System.Object"))
                    : null;
            }

        return DotNet.TryFindType(expand(from), out var type) && DotNetResult(type, name, parameters) is { } result
            ? (result, false, from)
            : null;
    }

    // The parameters of each member of a name that an :implements or :extends clause can be writing, as their .NET types;
    // null where they cannot all be told.
    private List<Type[]>? InheritedParameters(FileInfo file, SourceLists source, SExprBase from, string name, int parameters,
        Func<SExprBase, Type?> resolve, int depth = 0)
    {
        var declared = from.ToSyntax();
        var slash = declared.LastIndexOf('/');
        if (depth >= 8) return null;
        foreach (var (form, own) in ListsWithin(file, source))
        {
            if (form is not { Count: > 2, First: Symbol { Name: "definterface" or "defclass" } } || form[1] is not Symbol named
                || named.Name != declared[(slash + 1)..] || slash > 0 && own)
                continue;
            var found = new System.Collections.Generic.List<Type[]>();
            foreach (var member in MembersOf(form).All.Where(m => m.Name == name
                         && m.Parameters.Count - (m.HasSelf ? 1 : 0) == parameters))
            {
                var types = member.Parameters.Skip(member.HasSelf ? 1 : 0)
                    .Select(p => p.Type is null ? null : resolve(p.Type)).ToArray();
                if (types.Contains(null)) return null;
                found.Add(types!);
            }

            foreach (var clause in form.Skip(2).OfType<List>())
                if (clause is { Count: > 1, First: KeywordValue { Name: "extends" or "implements" } })
                {
                    if (InheritedParameters(file, source, clause[1], name, parameters, resolve, depth + 1) is not { } further)
                        return null;
                    found.AddRange(further);
                }

            return found;
        }

        if (resolve(from) is not { } type) return null;
        Type[] searched = type.IsInterface ? [type, .. type.GetInterfaces()] : [type];
        const BindingFlags members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var methods = searched.SelectMany(t => t.GetMethods(members))
            .Where(m => m.Name == name && m.IsVirtual && m.GetParameters().Length == parameters).ToList();
        return methods.Any(m => m.ContainsGenericParameters || m.GetParameters().Any(p => p.ParameterType.IsByRef))
            ? null
            : [.. methods.Select(m => m.GetParameters().Select(p => p.ParameterType).ToArray())];
    }

    // Only a type that a value can plainly fail to be is given: a number, a string, a character or a Boolean.
    private static SExprBase? DotNetResult(Type type, string name, int? parameters)
    {
        Type[] searched = type.IsInterface ? [type, .. type.GetInterfaces()] : [type];
        const BindingFlags members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var results = (parameters is null
                ? searched.SelectMany(t => t.GetProperties(members)).Where(p => p.Name == name).Select(p => p.PropertyType)
                : searched.SelectMany(t => t.GetMethods(members))
                    .Where(m => m.Name == name && m.IsVirtual && m.GetParameters().Count(p => !p.IsOut) == parameters)
                    .Select(m => m.ReturnType))
            .Distinct()
            .ToList();
        return results is [var result] && (result.IsPrimitive || result == typeof(string) || result == typeof(decimal))
            ? new Symbol(result.Name)
            : null;
    }
}
