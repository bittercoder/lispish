namespace Lispish;

public sealed partial class Evaluator
{
    // A name written with dots that nothing is bound to, read as the chain of members it stands for.
    internal sealed record Link(string Name, bool NullSafe);

    internal sealed record Chain(string Written, Symbol Root, Link[] Links, bool StaticRoot);

    // Type.Member, as a .NET developer would write it, is Type:Member, and what follows is read with .Member, one after
    // another: System.Environment.CurrentDirectory.Length is (.Length System.Environment:CurrentDirectory). The root is a
    // variable, if the first part of the name is bound, and otherwise the static member of the longest start of the name
    // that is a type, so System.Environment.SpecialFolder.Desktop is the nested type's Desktop. The dots inside a generic
    // type's arguments are not looked at. A name that is itself bound is never read this way.
    //
    // A ? after a part, as in a?.B, gives nil if what is before it is nil, ending the chain, and a ? before the name
    // does so at every part.
    internal static Chain? DotChain(Symbol symbol, Environment env)
    {
        if (symbol.Package is { } package) return QualifiedChain(symbol, package);

        var written = symbol.Name;
        if (written.Length < 3 || written[0] == '.' || !written.Contains('.')) return null;

        var home = symbol.Home ?? env;
        return home.TryLookup(symbol, out _) ? null : SplitChain(symbol, env, home);
    }

    // Apart from DotChain, which .Member goes through each time, as the lambdas here make a method allocate on entry.
    private static Chain? SplitChain(Symbol symbol, Environment env, Environment home)
    {
        var written = symbol.Name;
        var everyLink = written[0] == '?';
        if (DotParts(everyLink ? written[1..] : written) is not { } parts) return null;
        if (parts.Skip(1).Any(part => !char.IsLetter(part.Text[0]) && part.Text[0] != '_')) return null;

        Link[] LinksFrom(int first) => parts.Skip(first)
            .Select((part, n) => new Link(part.Text, everyLink || parts[first + n - 1].Safe)).ToArray();

        if (home.TryLookup(parts[0].Text, out _))
            return new Chain(written, symbol with { Name = parts[0].Text }, LinksFrom(1), false);

        for (var member = parts.Count - 1; member >= 1; member--)
        {
            if (parts.Take(member).Any(part => part.Safe)) continue;

            var type = string.Join('.', parts.Take(member).Select(part => part.Text));
            if (DotNet.TryFindType(ExpandTypeName(type, symbol, env), out _))
                return new Chain(written, symbol with { Name = parts[member].Text, Package = type },
                    LinksFrom(member + 1), true);
        }

        return null;
    }

    // Type:Member written with a ? before it, or with parts after the member as in Type:Member.A.B, which are read as
    // the chain they stand for. The ? has no meaning for the type, but is allowed so that it can start any name.
    private static Chain? QualifiedChain(Symbol symbol, string package)
    {
        if (symbol.IsInternal || package.Length == 0) return null;
        var everyLink = package[0] == '?';
        if (!everyLink && !symbol.Name.Contains('.')) return null;
        if (DotParts(symbol.Name) is not { } parts || parts.Skip(1).Any(part => !char.IsLetter(part.Text[0]) && part.Text[0] != '_')) return null;
        if (!everyLink && parts.Count == 1) return null;

        var root = symbol with { Name = parts[0].Text, Package = everyLink ? package[1..] : package };
        var links = parts.Skip(1).Select((part, n) => new Link(part.Text, everyLink || parts[n].Safe)).ToArray();
        return new Chain(symbol.ToSyntax(), root, links, true);
    }

    // Whether a symbol could be a chain, which is quick to tell, as most symbols are not.
    internal static bool MayBeChain(Symbol symbol) => symbol.Package is { Length: > 0 } package
        ? package[0] == '?' || symbol.Name.Contains('.')
        : symbol.Name.Contains('.');

    // The parts of a name that are divided by dots, not counting those inside a generic type's arguments, each with
    // whether a ? follows it, as in a?.B. Null if a part has nothing in it.
    internal static System.Collections.Generic.List<(string Text, bool Safe)>? DotParts(string name)
    {
        var parts = new System.Collections.Generic.List<(string Text, bool Safe)>();
        var start = 0;
        var depth = 0;
        for (var i = 0; i <= name.Length; i++)
        {
            if (i < name.Length && name[i] == '<') depth++;
            else if (i < name.Length && name[i] == '>') depth--;
            else if (i == name.Length || name[i] == '.' && depth == 0)
            {
                var text = name[start..i];
                var safe = i < name.Length && text.EndsWith('?');
                if (safe) text = text[..^1];
                if (text.Length == 0) return null;
                parts.Add((text, safe));
                start = i + 1;
            }
        }

        return parts;
    }

    // A place or an expression written Type.Member, as the Type:Member it stands for; anything else as it was.
    internal static SExprBase WithColon(SExprBase written, Environment env) =>
        written is Symbol symbol && MayBeChain(symbol) && DotChain(symbol, env) is { Links.Length: 0 } chain ? chain.Root : written;

    private static List Quoted(SExprBase value) => new(new Symbol("quote"), value);

    private static EvalException NilIn(Chain chain, Link link, SourcePosition at) => new(
        $".{link.Name} was read from nil in {chain.Written}; write ?. to give nil along", at);

    // The value after the first "count" links of a chain, or null where a ?. stopped it at a nil. A method that takes
    // nothing is called, as a property is read, and one that needs arguments has to be called first; "call" is the call that
    // the chain is the head of, if it is.
    private SExprBase? WalkChain(Chain chain, int count, Environment env, SourcePosition at, List? call = null)
    {
        SExprBase value;
        if (chain.StaticRoot && chain.Links.Length > 0 && StaticMethods(chain.Root, env, at) is { Length: > 0 } methods)
        {
            if (!methods.Any(DotNet.TakesNothing)) throw NeedsCalling(chain, -1, methods, call, at);
            value = Eval(new List(chain.Root) { Position = at }, env);
        }
        else
        {
            value = Eval(chain.Root, env);
        }

        for (var i = 0; i < count; i++)
        {
            var link = chain.Links[i];
            if (value is NilValue)
                return link.NullSafe ? null : throw NilIn(chain, link, at);

            if (DotNet.TargetType(value) is { } owner && InstanceMethods(owner, link.Name) is { Length: > 0 } found
                && !found.Any(DotNet.TakesNothing))
                throw NeedsCalling(chain, i, found, call, at);

            value = Eval(List.Cons(new Symbol("." + link.Name) { Position = at }, new List(Quoted(value)), at), env);
        }

        return value;
    }

    // The static methods of the type that a root names, if it names no field or property: what it is if it is a method.
    private static System.Reflection.MethodInfo[] StaticMethods(Symbol root, Environment env, SourcePosition at)
    {
        if (root.Name.Contains('<') || root.Package is null) return [];
        var type = DotNet.FindType(ExpandTypeName(root.Package, root, env), at);
        return type.ContainsGenericParameters ? [] : MethodsOnly(DotNet.StaticMembers(type, root.Name));
    }

    private static System.Reflection.MethodInfo[] InstanceMethods(Type type, string name) =>
        name.Contains('<') ? [] : MethodsOnly(type.GetMember(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance));

    // The methods among the members of a name, none if there is a field or a property of it.
    private static System.Reflection.MethodInfo[] MethodsOnly(System.Reflection.MemberInfo[] members) =>
        members.Any(DotNet.IsValueMember)
            ? []
            : [.. members.OfType<System.Reflection.MethodInfo>().Where(m => !m.IsSpecialName)];

    // The error for a method of a chain that has to be called, which shows the call: the method with a placeholder for
    // each of its arguments, and then the parts that follow it, each taken from the one before.
    private static EvalException NeedsCalling(Chain chain, int at, System.Reflection.MethodInfo[] methods, List? call, SourcePosition position)
    {
        var parts = DotParts(chain.Written.TrimStart('?'))!;
        // As written, with the ? that passes nil along, except after the method itself, which is where the call is made.
        var shown = parts.Take(parts.Count - chain.Links.Length + at + 1).ToList();
        var prefix = string.Join('.', shown.Select((p, n) => p.Text + (p.Safe && n < shown.Count - 1 ? "?" : "")));
        var shortest = methods.OrderBy(m => m.GetParameters().Length).ThenBy(m => string.Join(' ', m.GetParameters().Select(p => p.Name)), StringComparer.Ordinal).First();
        var expression = $"({prefix}{string.Concat(shortest.GetParameters().Select(p => $" <{p.Name}>"))})";
        for (var i = at + 1; i < chain.Links.Length; i++)
        {
            var arguments = call is not null && i == chain.Links.Length - 1 ? string.Concat(call.Rest.Select(a => " " + a.ToSyntax())) : "";
            expression = $"(.{chain.Links[i].Name} {expression}{arguments})";
        }

        // The method may be the last part, read as a value, with nothing after it to use its result.
        return DotNet.NeedsCalling(prefix, at + 1 < chain.Links.Length ? chain.Links[at + 1].Name : null, expression, methods, position);
    }

    private SExprBase EvalChain(Chain chain, SourcePosition at, Environment env) =>
        WalkChain(chain, chain.Links.Length, env, at) ?? NilValue.Instance;

    // (a.B.Method argument...): the last part is called with the arguments and the others are read. This is the call
    // as (.Method a.B argument...), or nil where a ?. stopped the chain, so that code that waits can go on from there.
    private SExprBase ChainCall(Chain chain, List call, Environment env)
    {
        var receiver = WalkChain(chain, chain.Links.Length - 1, env, call.Position, call);
        if (receiver is null) return NilValue.Instance;

        var last = chain.Links[^1];
        if (receiver is NilValue)
            return last.NullSafe ? NilValue.Instance : throw NilIn(chain, last, call.Position);

        var arguments = new SExprBase[call.Count];
        arguments[0] = Quoted(receiver);
        for (var i = 1; i < call.Count; i++) arguments[i] = call[i];
        return List.Cons(new Symbol("." + last.Name) { Position = call.Position }, new List(arguments), call.Position);
    }

    private SExprBase EvalChainCall(Chain chain, List call, Environment env) => Eval(ChainCall(chain, call, env), env);

    // The object that the last part of a place such as a.B.C is set on, or null where a ?. stopped the chain.
    internal SExprBase? PlaceOwner(Chain chain, SourcePosition at, Environment env)
    {
        var owner = WalkChain(chain, chain.Links.Length - 1, env, at);
        var last = chain.Links[^1];
        if (owner is NilValue) return last.NullSafe ? null : throw NilIn(chain, last, at);

        // Reading a struct from a member gives a copy, so changing it would change nothing else.
        if (owner is DotNetObject { Value: ValueType and not Enum } or TypedValue { Value: ValueType and not Enum }
            && (chain.StaticRoot || chain.Links.Length > 1))
            throw CopyOfStruct("." + last.Name, default);
        return owner;
    }

    internal static EvalException CopyOfStruct(string member, SourcePosition at) =>
        new($"{member} cannot be set on a copy of a struct; give the copy a name, change it, and set it back", at)
        {
            Explain = _ => new Diagnostic("A copy of a struct")
            {
                Primary = new Label(default, $"{member} would be set on a copy, which is then thrown away"),
                Hint = "Give the copy a name, set the member on it, and set it back where it was read from."
            }
        };

    // The member of an object, or of a type, that the first part of add! or remove! names: null if it names neither.
    // What it is a member of is evaluated, and the handler is for the form to evaluate after it.
    internal MemberPlace? ReadMemberPlace(SExprBase written, SourcePosition at, Environment env)
    {
        switch (WithColon(written, env))
        {
            case Symbol dotted when MayBeChain(dotted) && DotChain(dotted, env) is { } chain:
                return PlaceOwner(chain, at, env) is { } owner
                    ? new ObjectMember("." + chain.Links[^1].Name, [owner])
                    : NilMember.Instance;
            case Symbol { Package: not null } member:
                return new StaticMember(ExpandMember(member, env));
            case List { IsEmpty: false, First: Symbol { Package: null } head } place when DotNet.IsMemberName(head.Name):
                return new ObjectMember(head.Name, place.Rest.Select(a => EvalArgument(a, env)).ToArray());
            default:
                return null;
        }
    }

    // Whether an expression reads or calls a .NET member.
    internal static bool IsMemberUse(SExprBase expression, Environment env) => expression is Symbol { Package: not null }
        or List { IsEmpty: false, First: Symbol { Package: not null } }
        || expression is Symbol plain && MayBeChain(plain) && DotChain(plain, env) is not null
        || expression is List { IsEmpty: false, First: Symbol head } && (DotNet.IsMemberName(head.Name) || DotChain(head, env) is not null);

    // Name<Type>, where Name is bound to a generic .NET method, such as by (define Name System.Enum:TryParse).
    private BuiltinFunction Specialise(Symbol symbol, Environment env)
    {
        var at = symbol.Position;
        var home = symbol.Home ?? env;
        if (!TypeNames.TrySplitGeneric(symbol.Name, out var definition, out var arguments)
            || definition[..definition.IndexOf('<')] is var name && !home.TryLookup(name, out var value))
            throw Unbound(symbol, home, at);

        if (value is not BuiltinFunction { Specialise: { } specialise })
            throw new EvalException($"{name} takes no type arguments", at);

        return specialise(arguments.Select(a => ExpandArgument(a, symbol, env))
            .Select(a => DotNet.TryFindArgument(a, out var type) ? type : throw DotNet.UnknownType(a, at)).ToArray());
    }

    // The type name written with any aliases in it, such as List<Day>, replaced by what they stand for.
    // Names in "local" mean what they do where they are written, not what an alias says. A name that "env" has no alias
    // for is looked for in "otherwise", where the code is run, unless it is a .NET type's own name, such as string, which
    // an alias of the caller's is not to take from a macro's template.
    internal static string ExpandAliases(
        string written, Environment env, IReadOnlyCollection<string>? local = null, Environment? otherwise = null)
    {
        var open = written.IndexOf('<');
        if (local?.Contains(written) == true) return written;
        if (open < 0) return TryAlias(written, env, otherwise, out var type) ? type : written;

        var definition = written[..open];
        if (TryAlias(definition, env, otherwise, out var aliased))
            definition = aliased.IndexOf('<') is >= 0 and var bracket ? aliased[..bracket] : aliased;

        return TypeNames.TrySplitGeneric(written, out _, out var arguments)
            ? ExpandArguments(definition, arguments, env, local, otherwise)
            : definition + written[open..];
    }

    private static bool TryAlias(string name, Environment env, Environment? otherwise, out string type) =>
        env.TryLookupAlias(name, out type)
        || otherwise?.TryLookupAlias(name, out type) == true
        && TypeAliases.Open(name) is null;

    // Apart from ExpandAliases, which every Type:Member goes through, as the lambda would make it allocate on entry.
    private static string ExpandArguments(string definition, IEnumerable<string> arguments, Environment env,
        IReadOnlyCollection<string>? local, Environment? otherwise) =>
        $"{definition}<{string.Join(",", arguments.Select(a => ExpandArgument(a, env, local, otherwise)))}>";

    private static string ExpandArgument(string written, Environment env,
        IReadOnlyCollection<string>? local, Environment? otherwise)
    {
        if (written.EndsWith("[]", StringComparison.Ordinal))
            return ExpandArgument(written[..^2], env, local, otherwise) + "[]";
        if (local?.Contains(written) == true || TryAlias(written, env, otherwise, out _))
            return ExpandAliases(written, env, local, otherwise);
        var name = Current?.GenericUnionName(written, env) ?? written;
        return Current?.RecordClassName(name, env)
               ?? (otherwise is null ? null : Current?.RecordClassName(name, otherwise))
               ?? ExpandAliases(written, env, local, otherwise);
    }

    // What a symbol is looked up in: the scope that a macro's template writes it in, and then the one the code is run
    // in, as the expansion itself may have defined the name there, with import, defclass or defrecord. Every place that
    // a type is named goes by this.
    private static (Environment First, Environment? Then) ScopesOf(Symbol written, Environment env) =>
        written.Home is { } home ? (home, env) : (env, null);

    // A type's name, written in "from" or being all of it, with the aliases in it expanded.
    internal static string ExpandTypeName(
        string written, Symbol from, Environment env, IReadOnlyCollection<string>? local = null)
    {
        var (first, then) = ScopesOf(from, env);
        return ExpandAliases(written, first, local, then);
    }

    internal static string ExpandTypeName(Symbol written, Environment env, IReadOnlyCollection<string>? local = null) =>
        ExpandTypeName(written.Name, written, env, local);

    // A Type:Member symbol with the aliases in it expanded.
    internal static Symbol ExpandMember(Symbol member, Environment env)
    {
        var type = ExpandTypeName(member.Package!, member, env);
        var name = ExpandTypeArguments(member, env);
        return type == member.Package && name == member.Name
            ? member
            : new Symbol(name, type, member.IsInternal) { Position = member.Position };
    }

    // The namespaces whose extension methods a .Member that is written here can be.
    private static ImportSet ImportsFor(Symbol member, Environment env)
    {
        var (first, then) = ScopesOf(member, env);
        return then is null ? first.ImportsInScope : first.ImportsInScope.Union(then.ImportsInScope);
    }

    // The aliases among a member's type arguments. The member's own name is never an alias.
    private static string ExpandTypeArguments(Symbol member, Environment env) =>
        TypeNames.TrySplitGeneric(member.Name, out _, out var arguments)
            ? WithTypeArguments(member, arguments, env)
            : member.Name;

    // Apart, as every member that is named goes through the above, and what a lambda closes over is made on the way in.
    private static string WithTypeArguments(Symbol member, IEnumerable<string> arguments, Environment env) =>
        $"{member.Name[..member.Name.IndexOf('<')]}<{string.Join(",", arguments.Select(a => ExpandArgument(a, member, env)))}>";

    private static string ExpandArgument(string written, Symbol from, Environment env)
    {
        var (first, then) = ScopesOf(from, env);
        return ExpandArgument(written, first, null, then);
    }
}
