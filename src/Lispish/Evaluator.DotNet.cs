using P = Lispish.CoreFormParts;

namespace Lispish;

public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> WritingForms => new()
    {
        ["set!"] = new("(set! place value)", "Sets a property, field or indexer, where the place is a variable, Type:Member or (.Member object).") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalSet(form, context.KernelScope)), WrittenParts = ["place", "value"], Parts = [P.Place("place") with { MemberIsWritten = true }, P.Value("value")] },
        ["add!"] = new("(add! event handler)", "Adds a handler to a .NET event, written as Type:Event or (.Event object).") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalEvent(form, context.KernelScope, add: true)), WrittenParts = ["event", "handler"], Parts = [P.Place("event"), P.Value("handler")] },
        ["remove!"] = new("(remove! event handler)", "Removes a handler from a .NET event, written as Type:Event or (.Event object).") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalEvent(form, context.KernelScope, add: false)), WrittenParts = ["event", "handler"], Parts = [P.Place("event"), P.Value("handler")] }
    };

    private static Dictionary<string, SpecialForm> ImportForms => new()
    {
        ["import"] = new("(import Type :as Name), (import Namespace) or (import (Namespace Type...))", "Lets Name be written for a .NET type, or the extension methods of a namespace be called, or each type of a list be written by its name.", "Type") { Evaluate = static (context, form) => Step.Value(EvalImport(form, context.KernelScope)), Parts = [FormPart.Data("[type or namespace...]")], Arity = new(1, int.MaxValue, "type or namespace") }
    };

    // (new Type argument...) makes a .NET object.
    private SExprBase EvalNew(List list, Environment env)
    {
        if (list.Count < 2 || list[1] is not Symbol { Package: null } name)
            throw Misshapen("new expects (new Type argument...)", list,
                list.Count >= 2 ? list[1] : null, list.Count >= 2 ? "this is not a type" : null,
                list.Count >= 2 && list[1] is List { IsEmpty: false, First: Symbol generic } genericForm
                    ? $"Write a generic type with angle brackets: {generic.ToSyntax()}<{string.Join(", ", genericForm.Rest.Select(t => t.ToSyntax()))}>."
                    : null);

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

    // A name written with dots that nothing is bound to, read as the chain of members it stands for.
    private sealed record Link(string Name, bool NullSafe);

    private sealed record Chain(string Written, Symbol Root, Link[] Links, bool StaticRoot);

    // Type.Member, as a .NET developer would write it, is Type:Member, and what follows is read with .Member, one after
    // another: System.Environment.CurrentDirectory.Length is (.Length System.Environment:CurrentDirectory). The root is a
    // variable, if the first part of the name is bound, and otherwise the static member of the longest start of the name
    // that is a type, so System.Environment.SpecialFolder.Desktop is the nested type's Desktop. The dots inside a generic
    // type's arguments are not looked at. A name that is itself bound is never read this way.
    //
    // A ? after a part, as in a?.B, gives nil if what is before it is nil, ending the chain, and a ? before the name
    // does so at every part.
    private static Chain? DotChain(Symbol symbol, Environment env)
    {
        if (symbol.Package is { } package) return QualifiedChain(symbol, package);

        var written = symbol.Name;
        if (written.Length < 3 || written[0] == '.' || !written.Contains('.')) return null;

        var home = symbol.Home ?? env;
        if (home.TryLookup(symbol, out _)) return null;

        var everyLink = written[0] == '?';
        if (DotParts(everyLink ? written[1..] : written) is not { } parts) return null;
        if (parts.Skip(1).Any(part => !char.IsLetter(part.Text[0]) && part.Text[0] != '_')) return null;

        Link[] LinksFrom(int first) => parts.Skip(first)
            .Select((part, n) => new Link(part.Text, everyLink || parts[first + n - 1].Safe)).ToArray();

        if (home.TryLookup(parts[0].Text, out _))
            return new Chain(written, new Symbol(parts[0].Text) { Position = symbol.Position }, LinksFrom(1), false);

        for (var member = parts.Count - 1; member >= 1; member--)
        {
            if (parts.Take(member).Any(part => part.Safe)) continue;

            var type = string.Join('.', parts.Take(member).Select(part => part.Text));
            if (DotNet.TryFindType(ExpandAliases(type, home), out _))
                return new Chain(written, new Symbol(parts[member].Text, type) { Position = symbol.Position },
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

        var root = new Symbol(parts[0].Text, everyLink ? package[1..] : package) { Position = symbol.Position };
        var links = parts.Skip(1).Select((part, n) => new Link(part.Text, everyLink || parts[n].Safe)).ToArray();
        return new Chain(symbol.ToSyntax(), root, links, true);
    }

    // Whether a symbol could be a chain, which is quick to tell, as most symbols are not.
    private static bool MayBeChain(Symbol symbol) => symbol.Package is { Length: > 0 } package
        ? package[0] == '?' || symbol.Name.Contains('.')
        : symbol.Name.Contains('.');

    // The parts of a name that are divided by dots, not counting those inside a generic type's arguments, each with
    // whether a ? follows it, as in a?.B. Null if a part has nothing in it.
    private static System.Collections.Generic.List<(string Text, bool Safe)>? DotParts(string name)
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
    private static SExprBase WithColon(SExprBase written, Environment env) =>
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
        var type = DotNet.FindType(ExpandAliases(root.Package, env), at);
        return type.ContainsGenericParameters ? [] : MethodsOnly(DotNet.StaticMembers(type, root.Name));
    }

    private static System.Reflection.MethodInfo[] InstanceMethods(Type type, string name) =>
        name.Contains('<') ? [] : MethodsOnly(type.GetMember(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance));

    // The methods among the members of a name, none if there is a field or a property of it.
    private static System.Reflection.MethodInfo[] MethodsOnly(System.Reflection.MemberInfo[] members) =>
        members.Any(m => m is System.Reflection.FieldInfo || m is System.Reflection.PropertyInfo p && p.GetIndexParameters().Length == 0)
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
    private SExprBase? PlaceOwner(Chain chain, SourcePosition at, Environment env)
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

    // (set! place value) sets a property, field or indexer, where the place is written as it would be to read it.
    private SExprBase EvalSet(List list, Environment env)
    {
        const string usage = "set! expects (set! place value), where a place is a variable, Type:Member or (.Member object)";
        if (list.Count != 3) throw BadForm(usage, list, env);

        try
        {
            switch (WithColon(list[1], env))
            {
                case Symbol written when MayBeChain(written) && DotChain(written, env) is { } chain:
                {
                    if (PlaceOwner(chain, list.Position, env) is not { } owner) return NilValue.Instance;
                    var value = Eval(list[2], env);
                    DotNet.WriteMember("." + chain.Links[^1].Name, [owner], value);
                    return value;
                }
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
                    throw Misshapen(usage, list, list[1], "this is not a place that can be set");
            }
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(list.Position);
        }
    }

    private static EvalException CopyOfStruct(string member, SourcePosition at) =>
        new($"{member} cannot be set on a copy of a struct; give the copy a name, change it, and set it back", at)
        {
            Explain = _ => new Diagnostic("A copy of a struct")
            {
                Primary = new Label(default, $"{member} would be set on a copy, which is then thrown away"),
                Hint = "Give the copy a name, set the member on it, and set it back where it was read from."
            }
        };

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
                case Symbol written when MayBeChain(written) && DotChain(written, env) is { } chain:
                    if (PlaceOwner(chain, list.Position, env) is { } owner)
                        DotNet.ChangeEvent("." + chain.Links[^1].Name, [owner], Eval(list[2], env), add);
                    break;
                case Symbol { Package: not null } member:
                    DotNet.ChangeStaticEvent(ExpandAliases(member, member.Home ?? env), Eval(list[2], env), add);
                    break;
                case List { IsEmpty: false, First: Symbol { Package: null } head } place
                    when DotNet.IsMemberName(head.Name):
                    var args = place.Rest.Select(a => EvalArgument(a, env)).ToArray();
                    DotNet.ChangeEvent(head.Name, args, Eval(list[2], env), add);
                    break;
                default:
                    throw Misshapen(usage, list, list[1], "this is not an event",
                        add ? "add! subscribes to a .NET event, as in (add! button.Click handler). To add to a set or a map, use conj."
                            : "remove! takes a handler off a .NET event. To remove from a set, use disj.");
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
        || expression is Symbol plain && MayBeChain(plain) && DotChain(plain, env) is not null
        || expression is List { IsEmpty: false, First: Symbol head } && (DotNet.IsMemberName(head.Name) || DotChain(head, env) is not null);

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
