using System.Reflection;

namespace Lispish.LanguageServer;

// What a member of an :implements or :extends clause is to give, as the interface or base class says.
internal sealed partial class Server
{
    // Parameters is how many a method takes besides this, or null for a property. Own is whether the file itself wrote
    // the type.
    private (SExprBase Type, bool Own)? InheritedResult(
        FileInfo file, SourceLists source, SExprBase from, string name, int? parameters, int depth = 0)
    {
        var declared = from.ToSyntax();
        if (depth < 8)
            foreach (var (form, own) in ListsWithin(file, source))
            {
                if (form is not { Count: > 2, First: Symbol { Name: "definterface" or "defclass" } } || form[1] is not Symbol named
                    || named.Name != declared.Split('/')[^1])
                    continue;
                var members = MembersOf(form);
                if (parameters is null)
                {
                    if (members.Properties.TryGetValue(name, out var property)) return (property, own);
                }
                else
                {
                    var found = members.All.Where(m => m.Name == name
                        && m.Parameters.Count - (m.HasSelf ? 1 : 0) == parameters).ToList();
                    if (found.Count > 0)
                        return found.Count == 1 && found[0].Returns is { } returns ? (returns, own) : null;
                }

                foreach (var clause in form.Skip(2).OfType<List>())
                    if (clause is { Count: > 1, First: KeywordValue { Name: "extends" or "implements" } }
                        && InheritedResult(file, source, clause[1], name, parameters, depth + 1) is { } further)
                        return further;
                // A class with no base class of its own is an object.
                return DotNetResult(typeof(object), name, parameters);
            }

        return DotNet.TryFindType(declared, out var type) ? DotNetResult(type, name, parameters) : null;
    }

    // Only a type that a value can plainly fail to be is given: a number, a string, a character or a Boolean.
    private static (SExprBase Type, bool Own)? DotNetResult(Type type, string name, int? parameters)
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
            ? (new Symbol(result.Name), false)
            : null;
    }
}
