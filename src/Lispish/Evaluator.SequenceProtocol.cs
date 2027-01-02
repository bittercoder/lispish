namespace Lispish;

// empty?, first and rest are generic functions. Lists, lazy sequences, .NET collections and nil have built-in methods, and a record type
// with methods for all three is a sequence too. Only records can join them in this way.
public sealed partial class Evaluator : ISequenceProtocol
{
    private static readonly LispType[] BuiltInSequenceTypes = 
        [BuiltinType.List, BuiltinType.LazySeq, BuiltinType.Nil, BuiltinType.Vector, BuiltinType.HashMap, BuiltinType.Set,
         BuiltinType.Frame, BuiltinType.Enumerable];

    private GenericFunction _empty = null!;
    private GenericFunction _first = null!;
    private GenericFunction _rest = null!;

    private void DefineSequenceProtocol()
    {
        // A map or set is asked itself, as reading it as a sequence copies every item.
        _empty = DefineSequenceAccessor("empty?", "True if coll is nil or has no items. A type of your own is a sequence when it has this, first and rest.", sequence => Boolean(!sequence.TryUncons(out _, out _)),
            unordered: value => value switch { MapValue map => Boolean(map.Count == 0), SetValue set => Boolean(set.Count == 0), _ => null });
        _first = DefineSequenceAccessor("first", "The first item of coll, or nil if there is none.", sequence =>
            sequence.TryUncons(out var first, out _) ? first : NilValue.Instance,
            unordered: FirstUnordered);
        _rest = DefineSequenceAccessor("rest", "Everything but the first item of coll, which is () if there is none.", sequence =>
            sequence.TryUncons(out _, out var rest) ? (SExprBase)rest : List.Empty);
    }

    private static SExprBase? FirstUnordered(SExprBase value)
    {
        switch (value)
        {
            case MapValue map:
                foreach (var entry in map.Items) return VectorValue.Of([entry.Key, entry.Value]);
                return NilValue.Instance;
            case SetValue set:
                foreach (var item in set.Items) return item;
                return NilValue.Instance;
            default: return null;
        }
    }

    private GenericFunction DefineSequenceAccessor(
        string name, string doc, Func<ISequence, SExprBase> body, Func<SExprBase, SExprBase?>? unordered = null)
    {
        var generic = new GenericFunction(name, 1)
        {
            Parameters = new List(new Symbol("coll")),
            Doc = doc,
            ArityError = $"{name} takes exactly one argument",
            NoMethodError = args => NotAList(args[0], name, 0)
        };
        var builtin = new BuiltinFunction(name, (args, _) => unordered?.Invoke(args[0]) ?? body(AsSequence(args[0], name, 0)));
        foreach (var type in BuiltInSequenceTypes) generic.Add(new Method([type], builtin, default));
        _core.Define(name, generic);
        return generic;
    }

    bool ISequenceProtocol.IsSequence(RecordType type) =>
        _empty.HasMethodFor(type) && _first.HasMethodFor(type) && _rest.HasMethodFor(type);

    bool ISequenceProtocol.TryUncons(RecordValue record, out SExprBase first, out ISequence rest)
    {
        if (Answer(CallMethod(_empty, record), "empty?", default))
        {
            (first, rest) = (null!, List.Empty);
            return false;
        }

        first = CallMethod(_first, record);
        rest = AsSequence(CallMethod(_rest, record), "rest", -1); // InvokeMethod has checked that it is a sequence or nil
        return true;
    }

    // A method called while walking a sequence counts towards the call depth, as it may walk sequences itself.
    private SExprBase CallMethod(GenericFunction generic, RecordValue record)
    {
        SExprBase[] args = [record];
        var method = generic.Dispatch(args, default);
        var outer = Current;
        Current = this;
        try
        {
            EnterCall(method.Position);
            try
            {
                return InvokeMethod(generic, method, args, method.Position);
            }
            finally
            {
                _depth--;
            }
        }
        finally
        {
            Current = outer;
        }
    }

    private bool IsUserRestMethod(GenericFunction generic, Method method) => generic == _rest && !method.IsBuiltIn;

    // Whatever a user's rest method returns must be something that can be walked.
    private static SExprBase CheckRest(SExprBase value, SourcePosition method) =>
        value is NilValue || Sequences.IsSequence(value)
            ? value
            : throw new EvalException(
                $"rest: a method must return a sequence or nil, got {value.ToSyntax()}", method);
}
