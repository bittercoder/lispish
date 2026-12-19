namespace Lispish;

// (mutable-dict [(KeyType ValueType)] (key value)...) makes a .NET Dictionary, and (mutable-set [Type] item...) a HashSet. With
// no types written, they are those all the keys, values or items share, or else object.
public sealed partial class Evaluator
{
    // mutable-dict and mutable-set (and the old dict and hash-set) are not reserved, so a program that has its own function of either name calls that. Nor are let, cond,
    // defclass and defmethod, for a module that defines a macro of either name: it is what is called where the name is written in code of
    // its own, but not where a macro's template uses it, nor in core.lsp, so that all of those go on meaning Lispish's.
    private static bool IsRedefined(Symbol head, Environment env) =>
        head.Name is "mutable-dict" or "mutable-set" or "dict" or "hash-set" && (head.Home ?? env).TryLookup(head.Name, out _)
        || _specialFormsRedefined && head.Name is "let" or "cond" or "defclass" or "defmethod" && head.Home is null && head.Position.IsKnown
            && env.TryLookup(head.Name, out var bound) && bound is MacroValue;

    private static volatile bool _specialFormsRedefined;

    /// <summary>What is told when a program uses a name that has been renamed. It is told once for each name. Standard error unless set.</summary>
    public Action<string> DeprecationWarning { get; set; } = message => Console.Error.WriteLine("Warning: " + message);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _deprecated = new();

    // Says once that a name is old, if it is the old one that was written.
    private void Deprecated(string written, string old, string current)
    {
        if (written == old && _deprecated.TryAdd(old, true))
            DeprecationWarning($"{old} is the old name of {current}, which is what it makes. Use {current}.");
    }

    private SExprBase EvalDict(List list, Environment env)
    {
        var types = DictTypes(list, env);
        var entries = new System.Collections.Generic.List<(SExprBase Key, SExprBase Value)>();
        for (var rest = types is null ? list.Rest : list.Rest.Rest; !rest.IsEmpty; rest = rest.Rest)
        {
            var entry = DictEntry(rest.First, list);
            entries.Add((Eval(entry.First, env), Eval(entry.Rest.First, env)));
        }

        try
        {
            return DotNet.MakeDictionary(types?.Key, types?.Value, entries);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            // The keys and values are counted alternately.
            var written = e.Blame is { Argument: var index }
                ? DictEntry(list[(types is null ? 1 : 2) + index / 2], list)[index % 2]
                : null;
            throw PlaceOn(e, written, list.Position);
        }
    }

    private SExprBase EvalHashSet(List list, Environment env)
    {
        var type = list.Rest.IsEmpty ? null : TypeWritten(list[1], env);
        var written = type is null ? list.Rest : list.Rest.Rest;
        var items = written.Select(item => Eval(item, env)).ToArray();
        try
        {
            return DotNet.MakeHashSet(type, items);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw PlaceOn(e, e.Blame is { Argument: var index } ? written[index] : null, list.Position);
        }
    }

    // The type that a symbol names, or null if it is an ordinary expression: one that names no type, or that the program
    // has bound. The functions that convert numbers, such as int, leave their names meaning the types.
    private static Type? TypeWritten(SExprBase written, Environment env) =>
        written is Symbol { Package: null } name
        && (!(name.Home ?? env).TryLookup(name.Name, out var bound) || bound is BuiltinFunction)
        && DotNet.TryFindType(ExpandAliases(name.Name, name.Home ?? env), out var type)
            ? type
            : null;

    // The first thing in a dict is its types if it is two names of types. Otherwise it is an entry.
    private static (Type Key, Type Value)? DictTypes(List list, Environment env) =>
        !list.Rest.IsEmpty && list[1] is List { Count: 2 } pair
        && TypeWritten(pair.First, env) is { } key && TypeWritten(pair.Rest.First, env) is { } value
            ? (key, value)
            : null;

    private static List DictEntry(SExprBase written, List form) =>
        written is List { Count: 2 } entry
            ? entry
            : throw new EvalException($"mutable-dict entries are (key value), got {written.ToSyntax()}",
                written.Position.IsKnown ? written.Position : form.Position);

    // The dict with its keys and values evaluated, so that EvalDict can do the rest without waiting.
    private async ValueTask<List> ResolveDictAsync(List form, Environment env)
    {
        var items = form.ToArray();
        for (var i = DictTypes(form, env) is null ? 1 : 2; i < items.Length; i++)
        {
            var entry = DictEntry(items[i], form);
            items[i] = Rebuild(
            [
                LiteralAt(await Carry(EvalAsync(entry.First, env, tail: false)), entry.First),
                LiteralAt(await Carry(EvalAsync(entry.Rest.First, env, tail: false)), entry.Rest.First)
            ], entry.Position);
        }

        return Rebuild(items, form.Position);
    }

    private async ValueTask<List> ResolveHashSetAsync(List form, Environment env)
    {
        var items = form.ToArray();
        for (var i = items.Length > 1 && TypeWritten(items[1], env) is not null ? 2 : 1; i < items.Length; i++)
            items[i] = LiteralAt(await Carry(EvalAsync(items[i], env, tail: false)), items[i]);
        return Rebuild(items, form.Position);
    }
}
