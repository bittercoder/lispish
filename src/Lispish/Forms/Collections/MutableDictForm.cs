using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (mutable-dict [(KeyType ValueType)] (key value)...) makes a .NET Dictionary. With no types written, they are those all
/// the keys, or values, share, or else object.
/// </summary>
internal sealed class MutableDictForm() : WaitingForm("mutable-dict")
{
    protected override Evaluator.SpecialForm Describe() => new("(mutable-dict [(KeyType ValueType)] (key value)...)", "Makes a .NET Dictionary. With no types written, they are those the keys and values share, or else object.", "KeyType", "ValueType")
    {
        Redefinable = Redefinition.ByAnyBinding,
        Parts = [P.Group("[entry...]", P.Value("key"), P.Value("value"))],
        Arity = Evaluator.Arity.Unchecked
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Make(evaluator, form, env));
    }

    // The keys and values are waited for one at a time, and the dictionary then made of the form with them in it.
    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        var filling = new Filling(form.ToArray()) { Index = Types(form, env) is null ? 1 : 2 };
        progress.State = filling;
        return Next(evaluator, form, filling, env);
    }

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        var filling = (Filling)progress.State!;
        var entry = filling.Entry!;
        if (filling.Key is null)
        {
            filling.Key = Evaluator.LiteralAt(value, entry.First);
            return Wait.For(entry.Rest.First, env);
        }

        filling.Items[filling.Index++] =
            Evaluator.Rebuild([filling.Key, Evaluator.LiteralAt(value, entry.Rest.First)], entry.Position);
        filling.Key = null;
        return Next(evaluator, form, filling, env);
    }

    private static Wait Next(Evaluator evaluator, List form, Filling filling, Environment env)
    {
        if (filling.Index == filling.Items.Length)
            return Wait.Value(evaluator.Eval(Evaluator.Rebuild(filling.Items, form.Position), env));
        filling.Entry = Entry(filling.Items[filling.Index], form);
        return Wait.For(filling.Entry.First, env);
    }

    private sealed class Filling(SExprBase[] items)
    {
        public SExprBase[] Items => items;
        public int Index;
        public List? Entry;
        public List? Key;
    }

    private static SExprBase Make(Evaluator evaluator, List list, Environment env)
    {
        var types = Types(list, env);
        var entries = new System.Collections.Generic.List<(SExprBase Key, SExprBase Value)>();
        for (var rest = types is null ? list.Rest : list.Rest.Rest; !rest.IsEmpty; rest = rest.Rest)
        {
            var entry = Entry(rest.First, list);
            entries.Add((evaluator.Eval(entry.First, env), evaluator.Eval(entry.Rest.First, env)));
        }

        try
        {
            return DotNet.MakeDictionary(types?.Key, types?.Value, entries);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            // The keys and values are counted alternately.
            var written = e.Blame is { Argument: var index }
                ? Entry(list[(types is null ? 1 : 2) + index / 2], list)[index % 2]
                : null;
            throw Evaluator.PlaceOn(e, written, list.Position);
        }
    }

    // The first thing in a dict is its types if it is two names of types. Otherwise it is an entry.
    private static (Type Key, Type Value)? Types(List list, Environment env) =>
        !list.Rest.IsEmpty && list[1] is List { Count: 2 } pair
        && TypeNames.Written(pair.First, env) is { } key && TypeNames.Written(pair.Rest.First, env) is { } value
            ? (key, value)
            : null;

    private static List Entry(SExprBase written, List form) =>
        written is List { Count: 2 } entry
            ? entry
            : throw new EvalException($"mutable-dict entries are (key value), got {written.ToSyntax()}",
                written.Position.IsKnown ? written.Position : form.Position);
}
