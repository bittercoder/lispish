using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lispish;

// The items of immutable collections are checked once for a type, which is marked on what holds them: on each cell of a
// list, meaning that item and all after it, and against the array that a vector and its tails share.
internal static class Remembered
{
    private sealed record ArrayMark(TypeExpr Item, int From);

    private static readonly ConditionalWeakTable<SExprBase[], ArrayMark> Arrays = [];

    // By the immutable dictionary or set itself, so that a copy of a value with other items has no mark.
    private static readonly ConditionalWeakTable<object, TypeExpr> Wholes = [];

    public static bool Cells(List list, TypeExpr item, Func<SExprBase, SExprBase, bool>? passes)
    {
        var cell = list;
        for (; !cell.IsEmpty; cell = cell.Rest)
        {
            if (cell.Checked is TypeExpr mark && Covers(mark, item)) break;
            if (!Admit.Accepts(cell.First, item, passes)) return false;
        }

        // Where nothing had to be looked at there is nothing new to mark.
        if (cell == list || !Keeps(item, passes)) return true;
        for (var passed = list; !ReferenceEquals(passed, cell); passed = passed.Rest) passed.Checked = item;
        return true;
    }

    public static bool Array(ImmutableArray<SExprBase> items, int from, TypeExpr item, Func<SExprBase, SExprBase, bool>? passes)
    {
        var array = ImmutableCollectionsMarshal.AsArray(items)!;
        var end = array.Length;
        var kept = item;
        if (Arrays.TryGetValue(array, out var mark) && Covers(mark.Item, item))
        {
            if (mark.From <= from) return true;
            (end, kept) = (mark.From, mark.Item);
        }

        for (var i = from; i < end; i++)
            if (!Admit.Accepts(array[i], item, passes))
                return false;

        // What is marked further on stays as narrow as it was; the whole is marked with what all of it fits.
        // An empty one is shared by every evaluator, which a mark would keep what it holds alive for.
        if (array.Length > 0 && Keeps(item, passes)) Arrays.AddOrUpdate(array, new ArrayMark(Covers(kept, item) ? item : kept, from));
        return true;
    }

    // A dictionary or set is marked as a whole with its own type.
    public static bool IsMarked(object items, TypeExpr type) => Wholes.TryGetValue(items, out var mark) && Covers(mark, type);

    public static void Mark(object items, int count, TypeExpr type, Func<SExprBase, SExprBase, bool>? passes)
    {
        if (count > 0 && Keeps(type, passes)) Wholes.AddOrUpdate(items, type);
    }

    /// <summary>The type that a dictionary's or set's items were found to fit, or null.</summary>
    public static TypeExpr? MarkOf(object items) => Wholes.TryGetValue(items, out var mark) ? mark : null;

    // A dictionary or set made from a marked one keeps the mark if what was added fits it too.
    public static void Carry(object from, object to, IEnumerable<(SExprBase Key, SExprBase? Value)> added,
        Func<SExprBase, SExprBase, bool> passes)
    {
        if (MarkOf(from) is not NamedType mark) return;
        var fits = mark.Arguments switch
        {
            [var key, var value] => added.All(e =>
                Admit.Accepts(e.Key, key, passes) && Admit.Accepts(e.Value!, value, passes)),
            [var item] => added.All(e => Admit.Accepts(e.Key, item, passes)),
            _ => false
        };
        if (fits) Wholes.AddOrUpdate(to, mark);
    }

    // The same of a vector, of which the whole was marked.
    public static void CarryArray(ImmutableArray<SExprBase> from, ImmutableArray<SExprBase> to, IEnumerable<SExprBase> added,
        Func<SExprBase, SExprBase, bool> passes)
    {
        var array = ImmutableCollectionsMarshal.AsArray(from)!;
        if (to.Length > 0 && Arrays.TryGetValue(array, out var mark) && mark.From == 0
            && added.All(i => Admit.Accepts(i, mark.Item, passes)))
            Arrays.AddOrUpdate(ImmutableCollectionsMarshal.AsArray(to)!, mark);
    }

    // As far as it has been made: what is yet to be made of a lazy sequence is checked as it is used.
    public static bool Sequence(ISequence sequence, TypeExpr item, Func<SExprBase, SExprBase, bool>? passes)
    {
        var at = sequence;
        while (true)
        {
            if (at is ConsSequence cons)
            {
                if (cons.Checked is TypeExpr mark && Covers(mark, item)) break;
                if (!Admit.Accepts(cons.Head, item, passes)) return false;
                at = cons.Tail;
                continue;
            }

            var rest = at switch
            {
                List list => Cells(list, item, passes),
                VectorValue vector => Array(vector.Items, 0, item, passes),
                VectorTail tail => Array(tail.Items, tail.Start, item, passes),
                _ => true
            };
            if (!rest) return false;
            break;
        }

        // The end is not looked for where nothing was walked, as that would take as long as checking does.
        if (ReferenceEquals(at, sequence) || !Keeps(item, passes) || !IsMade(sequence)) return true;
        for (var passed = sequence; passed is ConsSequence cons && !ReferenceEquals(passed, at); passed = cons.Tail)
            cons.Checked = item;
        return true;
    }

    /// <summary>The lazy sequence that a sequence ends in, or null.</summary>
    public static LazySeq? LazyEnd(ISequence sequence)
    {
        while (sequence is ConsSequence cons) sequence = cons.Tail;
        return sequence as LazySeq;
    }

    public static bool IsMade(ISequence sequence) => LazyEnd(sequence) is null;

    // Asked of every call that takes a collection already checked, which is too often to work the relation out again.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string), bool> BuiltInFits = [];

    // Whether what was found to fit the one is known to fit the other.
    public static bool Covers(TypeExpr mark, TypeExpr asked) =>
        Same(mark, asked)
        || asked switch
        {
            UnionType union => CoversAny(mark, union.Choices),
            NamedType { Name: "Any", Arguments.Count: 0 } => true,
            NamedType { Arguments.Count: 0 } wide => mark is NamedType { Arguments.Count: 0 } narrow
                && BuiltInType.All.ContainsKey(narrow.Name) && BuiltInType.All.ContainsKey(wide.Name)
                && BuiltInFits.GetOrAdd((narrow.Name, wide.Name),
                    static (_, pair) => Relations.Fits(pair.narrow, pair.wide), (narrow, wide)),
            _ => false
        };

    // By index, as a lambda that reads the mark would be allocated on every call of Covers.
    private static bool CoversAny(TypeExpr mark, IReadOnlyList<TypeExpr> choices)
    {
        for (var i = 0; i < choices.Count; i++)
            if (Covers(mark, choices[i]))
                return true;
        return false;
    }

    // By what is checked, not by how it is written: a record that is defined again is another type.
    private static bool Same(TypeExpr a, TypeExpr b) => ReferenceEquals(a, b)
        || AllSame(a.Declared?.Arguments ?? [], b.Declared?.Arguments ?? []) && SameAsWritten(a, b);

    private static bool SameAsWritten(TypeExpr a, TypeExpr b) => (a, b) switch
    {
        (NamedType x, NamedType y) => x.Name == y.Name && AllSame(x.Arguments, y.Arguments),
        (DeclaredType { IsOnlyWritten: false } x, DeclaredType { IsOnlyWritten: false } y) => ReferenceEquals(x.Record, y.Record) && ReferenceEquals(x.Test, y.Test)
            && AllSame(x.Arguments, y.Arguments),
        (UnionType x, UnionType y) => AllSame(x.Choices, y.Choices),
        (IntersectionType x, IntersectionType y) => AllSame(x.All, y.All),
        (ValuesType x, ValuesType y) => x.Open == y.Open && x.Values.SequenceEqual(y.Values),
        (TupleType x, TupleType y) => AllSame(x.Items, y.Items),
        (FunctionType x, FunctionType y) => x.Equals(y),
        (ShapeType x, ShapeType y) => x.Entries.Count == y.Entries.Count && x.Entries.Zip(y.Entries)
            .All(p => p.First.Key == p.Second.Key && p.First.Optional == p.Second.Optional && Same(p.First.Type, p.Second.Type)),
        (BoundedType x, BoundedType y) => x.Bounds.Count == y.Bounds.Count && Same(x.Type, y.Type)
            && x.Bounds.Zip(y.Bounds).All(p => p.First.Name == p.Second.Name && p.First.Values.SequenceEqual(p.Second.Values)),
        _ => false
    };

    private static bool AllSame(IReadOnlyList<TypeExpr> a, IReadOnlyList<TypeExpr> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
            if (!Same(a[i], b[i]))
                return false;
        return true;
    }

    // Whether the answer for an immutable value can never change. A where test is asked each time, as is anything of what
    // may be a mutable collection.
    internal static bool Keeps(TypeExpr type, Func<SExprBase, SExprBase, bool>? passes) => type switch
    {
        // What a value of a variable's type may be turns on the value's own .NET type.
        TypeVariable => true,
        _ when TypeArguments.SumOf(type) is { } use => TypeArguments.Keeps(use.Definition, use.Arguments, passes),
        // What a cell holds changes.
        NamedType { Name: "Atom" or "TRef", Arguments.Count: > 0 } => false,
        NamedType named => KeepsName(named.Name) && named.Arguments.All(a => Keeps(a, passes)),
        // Without what runs them, a union's test is taken to pass.
        DeclaredType { IsOnlyWritten: false } declared => declared.Protocol is null && (declared.Record is not null || passes is not null)
            && (declared.Arguments.Count == 0 || declared.Declared is { } of
                && TypeArguments.Keeps(of.Definition, declared.Arguments, passes)),
        UnionType union => union.Choices.All(c => Keeps(c, passes)),
        IntersectionType all => all.All.All(c => Keeps(c, passes)),
        ValuesType or FunctionType => true,
        ShapeType shape => shape.Entries.All(e => Keeps(e.Type, passes)),
        // The length of what may be mutable can change, and a program's own constraint is asked each time, as a where test is.
        BoundedType { Type: NamedType { Name: not ("Any" or "Object") } held } bounded =>
            bounded.Bounds.All(b => b.Constraint is { IsBuiltIn: true }) && Keeps(held, passes),
        _ => false
    };

    private static bool KeepsName(string name) => BuiltInType.All.ContainsKey(name)
        ? name is not ("Array" or "Seq")
        : DotNet.TryFindType(name, out var found) && !typeof(System.Collections.IEnumerable).IsAssignableFrom(found);
}
