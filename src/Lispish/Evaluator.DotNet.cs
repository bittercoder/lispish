namespace Lispish;

public sealed partial class Evaluator
{
    // (new Type argument...) makes a .NET object.
    private SExprBase EvalNew(List list, Environment env)
    {
        if (list.Count < 2 || list[1] is not Symbol { Package: null } name)
            throw new EvalException("new expects (new Type argument...)", list.Position);

        var written = ExpandAliases(name.Name, name.Home ?? env);
        if (name.Name is "Type" or "type" && !DotNet.TryFindType(written, out _))
            throw BadForm("new expects (new Type argument...)", list, env);
        var type = DotNet.FindType(written, name.Position);
        var args = list.Rest.Rest.Select(a => EvalArgument(a, env)).ToArray();
        try
        {
            return DotNet.Construct(type, args);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(list.Position);
        }
    }

    // Type.Member, as a .NET developer would write it, is Type:Member. It is only that where nothing is bound to the name,
    // and the first part of it is not bound either, so a variable or a function named for a namespace still wins. The
    // type is the longest start of the name that is one, so System.Environment.SpecialFolder.Desktop is the nested type's
    // Desktop. The dots inside a generic type's arguments are not looked at.
    private static Symbol? DotMember(Symbol symbol, Environment env)
    {
        var name = symbol.Name;
        if (symbol.Package is not null || name.Length < 3 || name[0] == '.' || !name.Contains('.')) return null;

        var home = symbol.Home ?? env;
        if (home.TryLookup(symbol, out _) || home.TryLookup(name[..name.IndexOf('.')], out _)) return null;

        var depth = 0;
        for (var i = name.Length - 1; i > 0; i--)
        {
            switch (name[i])
            {
                case '>': depth++; break;
                case '<': depth--; break;
                case '.' when depth == 0 && i + 1 < name.Length && (char.IsLetter(name[i + 1]) || name[i + 1] == '_'):
                    var type = name[..i];
                    if (DotNet.TryFindType(ExpandAliases(type, home), out _))
                        return new Symbol(name[(i + 1)..], type) { Position = symbol.Position };
                    break;
            }
        }

        return null;
    }

    // A place or an expression written Type.Member, as the Type:Member it stands for; anything else as it was.
    private static SExprBase WithColon(SExprBase written, Environment env) =>
        written is Symbol { Package: null } symbol && DotMember(symbol, env) is { } member ? member : written;

    // (set! place value) sets a property, field or indexer, where the place is written as it would be to read it.
    private SExprBase EvalSet(List list, Environment env)
    {
        const string usage = "set! expects (set! place value), where a place is a variable, Type:Member or (.Member object)";
        if (list.Count != 3) throw BadForm(usage, list, env);

        try
        {
            switch (WithColon(list[1], env))
            {
                case Symbol { Package: null } variable:
                {
                    var value = Eval(list[2], env);
                    if (!env.Assign(variable.Name, value)) throw Unbound(variable, env, variable.Position.IsKnown ? variable.Position : list.Position);
                    return value;
                }
                case Symbol { Package: not null } member:
                {
                    var value = Eval(list[2], env);
                    DotNet.WriteStatic(ExpandAliases(member, member.Home ?? env), value);
                    return value;
                }
                case List { IsEmpty: false, First: Symbol { Package: null } head } place
                    when DotNet.IsMemberName(head.Name):
                {
                    var args = place.Rest.Select(a => EvalArgument(a, env)).ToArray();
                    // Reading a struct from a member gives a copy, so changing it would change nothing else.
                    if (args is [DotNetObject { Value: ValueType and not Enum } or TypedValue { Value: ValueType and not Enum }, ..] && IsMemberUse(place[1], env))
                        throw CopyOfStruct(head.Name, default);
                    var value = Eval(list[2], env);
                    DotNet.WriteMember(head.Name, args, value);
                    return value;
                }
                default:
                    throw new EvalException(usage, list.Position);
            }
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(list.Position);
        }
    }

    private static EvalException CopyOfStruct(string member, SourcePosition at) => new(
        $"{member} cannot be set on a copy of a struct; give the copy a name, change it, and set it back", at);

    // (add! event handler) and (remove! event handler), where the event is written as Type:Event or (.Event object).
    private SExprBase EvalEvent(List list, Environment env, bool add)
    {
        var form = add ? "add!" : "remove!";
        var usage = $"{form} expects ({form} event handler), where an event is Type:Event or (.Event object)";
        if (list.Count != 3) throw BadForm(usage, list, env);

        try
        {
            switch (WithColon(list[1], env))
            {
                case Symbol { Package: not null } member:
                    DotNet.ChangeStaticEvent(ExpandAliases(member, member.Home ?? env), Eval(list[2], env), add);
                    break;
                case List { IsEmpty: false, First: Symbol { Package: null } head } place
                    when DotNet.IsMemberName(head.Name):
                    var args = place.Rest.Select(a => EvalArgument(a, env)).ToArray();
                    DotNet.ChangeEvent(head.Name, args, Eval(list[2], env), add);
                    break;
                default:
                    throw new EvalException(usage, list.Position);
            }
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(list.Position);
        }

        return NilValue.Instance;
    }

    // Whether an expression reads or calls a .NET member.
    private static bool IsMemberUse(SExprBase expression, Environment env) => expression is Symbol { Package: not null }
        or List { IsEmpty: false, First: Symbol { Package: not null } }
        || expression is Symbol plain && DotMember(plain, env) is not null
        || expression is List { IsEmpty: false, First: Symbol head } && (DotNet.IsMemberName(head.Name) || DotMember(head, env) is not null);

    // Name<Type>, where Name is bound to a generic .NET method, such as by (define Name System.Enum:TryParse).
    private BuiltinFunction Specialise(Symbol symbol, Environment env)
    {
        var at = symbol.Position;
        if (!TypeNames.TrySplitGeneric(symbol.Name, out var definition, out var arguments)
            || definition[..definition.IndexOf('<')] is var name && !env.TryLookup(name, out var value))
            throw Unbound(symbol, env, at);

        if (value is not BuiltinFunction { Specialise: { } specialise })
            throw new EvalException($"{name} takes no type arguments", at);

        return specialise(arguments.Select(a => DotNet.FindType(ExpandAliases(a, env), at)).ToArray());
    }

    // (import Type :as Name) lets Name be written for the .NET type. (import Namespace) lets .Name call the extension
    // methods in the namespace.
    private static SExprBase EvalImport(List list, Environment env)
    {
        const string usage = "import expects (import Type :as Name), (import Namespace) or (import (Namespace Type...))";
        if (list.Count == 2 && list[1] is List { Count: >= 2, First: Symbol { Package: null } group } members)
            return ImportTypes(group, members.Rest, env, usage);

        if (list.Count == 2 && list[1] is Symbol { Package: null } space)
        {
            if (DotNet.Children(space.Name).Count == 0)
                throw new EvalException(
                    DotNet.TryFindType(ExpandAliases(space.Name, env), out _)
                        ? usage
                        : $"Unknown .NET namespace: {space.Name}", list.Position);
            env.Import(space.Name);
            return space;
        }

        if (list.Count != 4 || list[1] is not Symbol { Package: null } type
            || list[2] is not KeywordValue { Name: "as" }
            || list[3] is not Symbol { Package: null } alias || alias.Name.AsSpan().ContainsAny('.', '<'))
            throw new EvalException(usage, list.Position);

        var name = ExpandAliases(type.Name, env);
        DotNet.FindType(name, type.Position);
        env.DefineAlias(alias.Name, name);
        return alias;
    }

    // (import (Namespace Type...)) gives each type the name it has in the namespace, as Clojure's import does. A generic
    // type is imported open, so List stands for List<> and List<Todo> can be written.
    private static List ImportTypes(Symbol space, List names, Environment env, string usage)
    {
        var imported = new System.Collections.Generic.List<SExprBase>();
        foreach (var item in names)
        {
            if (item is not Symbol { Package: null } name || name.Name.AsSpan().ContainsAny('.', '<'))
                throw new EvalException(usage, item.Position);

            var full = $"{ExpandAliases(space.Name, env)}.{name.Name}";
            var found = new[] { "", "<>", "<,>", "<,,>", "<,,,>" }.Select(suffix => full + suffix)
                .FirstOrDefault(candidate => DotNet.TryFindType(candidate, out _));
            if (found is null) throw new EvalException($"Unknown .NET type: {full}", name.Position);
            env.DefineAlias(name.Name, found);
            imported.Add(name);
        }

        return new List(imported.ToArray());
    }

    // The type name written with any aliases in it, such as List<Day>, replaced by what they stand for.
    // Names in "local" mean what they do where they are written, not what an alias says.
    internal static string ExpandAliases(string written, Environment env, IReadOnlyCollection<string>? local = null)
    {
        var open = written.IndexOf('<');
        if (local?.Contains(written) == true) return written;
        if (open < 0) return env.TryLookupAlias(written, out var type) ? type : written;

        var definition = written[..open];
        if (env.TryLookupAlias(definition, out var aliased))
            definition = aliased.IndexOf('<') is >= 0 and var bracket ? aliased[..bracket] : aliased;

        return TypeNames.TrySplitGeneric(written, out _, out var arguments)
            ? $"{definition}<{string.Join(",", arguments.Select(a => ExpandAliases(a, env, local)))}>"
            : definition + written[open..];
    }

    // A Type:Member symbol, or a .Member<Type> name, with the aliases in it expanded.
    private static Symbol ExpandAliases(Symbol member, Environment env)
    {
        var type = ExpandAliases(member.Package!, env);
        var name = ExpandTypeArguments(member.Name, env);
        return type == member.Package && name == member.Name
            ? member
            : new Symbol(name, type, member.IsInternal) { Position = member.Position };
    }

    // The aliases among a member's type arguments. The member's own name is never an alias.
    private static string ExpandTypeArguments(string member, Environment env) =>
        TypeNames.TrySplitGeneric(member, out _, out var arguments)
            ? $"{member[..member.IndexOf('<')]}<{string.Join(",", arguments.Select(a => ExpandAliases(a, env)))}>"
            : member;
}
