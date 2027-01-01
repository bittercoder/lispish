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
        if (depth < 8 && DeclaredForm(file, source, from) is var (form, own))
        {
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

            foreach (var clause in InheritsFrom(form))
                if (InheritedResult(file, source, clause, name, parameters, expand, depth + 1) is { } further)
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
        if (depth >= 8) return null;
        if (DeclaredForm(file, source, from) is var (form, _))
        {
            var found = new System.Collections.Generic.List<Type[]>();
            foreach (var member in MembersOf(form).All.Where(m => m.Name == name
                         && m.Parameters.Count - (m.HasSelf ? 1 : 0) == parameters))
            {
                var types = member.Parameters.Skip(member.HasSelf ? 1 : 0)
                    .Select(p => p.Type is null ? null : resolve(p.Type)).ToArray();
                if (types.Contains(null)) return null;
                found.Add(types!);
            }

            foreach (var clause in InheritsFrom(form))
            {
                if (InheritedParameters(file, source, clause, name, parameters, resolve, depth + 1) is not { } further)
                    return null;
                found.AddRange(further);
            }

            return found;
        }

        if (resolve(from) is not { } type) return null;
        Type[] searched = type.IsInterface ? [type, .. type.GetInterfaces()] : [type];
        const BindingFlags members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var methods = searched.SelectMany(t => t.GetMethods(members))
            .Where(m => m.Name == name && DotNet.IsOverridable(m) && m.GetParameters().Length == parameters).ToList();
        return methods.Any(m => m.ContainsGenericParameters || m.GetParameters().Any(p => p.ParameterType.IsByRef))
            ? null
            : [.. methods.Select(m => m.GetParameters().Select(p => p.ParameterType).ToArray())];
    }

    // The types of the parameters of each method of a name that a clause can be writing, as written in definterface or
    // defclass, or as .NET names them; a type that cannot be told is null. Null where the methods cannot all be told.
    private List<SExprBase?[]>? InheritedSignatures(FileInfo file, SourceLists source, SExprBase from, string name,
        Func<SExprBase, Type?> resolve, int depth = 0)
    {
        if (depth >= 8) return null;
        var found = new System.Collections.Generic.List<SExprBase?[]>();
        if (DeclaredForm(file, source, from) is var (form, _))
        {
            found.AddRange(MembersOf(form).All.Where(m => m.Name == name && m.HasSelf)
                .Select(m => m.Parameters.Skip(1).Select(p => p.Type).ToArray()));
            foreach (var clause in InheritsFrom(form))
            {
                if (InheritedSignatures(file, source, clause, name, resolve, depth + 1) is not { } further) return null;
                found.AddRange(further);
            }

            return found;
        }

        if (resolve(from) is not { } type) return null;
        Type[] searched = type.IsInterface ? [type, .. type.GetInterfaces()] : [type];
        const BindingFlags members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        found.AddRange(searched.SelectMany(t => t.GetMethods(members))
            .Where(m => m.Name == name && DotNet.IsOverridable(m))
            // A method gives what .NET takes out, so is written without those.
            .Select(m => m.GetParameters().Where(p => !(p.IsOut && !p.IsIn))
                .Select(p => Written(p.ParameterType)).ToArray()));
        return found;

        static SExprBase? Written(Type type) =>
            type.IsPrimitive || type == typeof(string) || type == typeof(decimal) ? new Symbol(type.Name) : null;
    }

    // The definterface or defclass that a clause names, and whether the file itself wrote it.
    private (List Form, bool Own)? DeclaredForm(FileInfo file, SourceLists source, SExprBase from)
    {
        var declared = from.ToSyntax();
        var slash = declared.LastIndexOf('/');
        foreach (var (form, own) in ListsWithin(file, source))
            if (form is { Count: > 2, First: Symbol { Name: "definterface" or "defclass" } } && form[1] is Symbol named
                && named.Name == declared[(slash + 1)..] && !(slash > 0 && own))
                return (form, own);
        return null;
    }

    private static IEnumerable<SExprBase> InheritsFrom(List form) =>
        from clause in form.Skip(2).OfType<List>()
        where clause is { Count: > 1, First: KeywordValue { Name: "extends" or "implements" } }
        select clause[1];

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
