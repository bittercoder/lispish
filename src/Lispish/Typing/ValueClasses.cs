using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Lispish;

// The values that there are, in classes that no built-in type splits: whole numbers are banded where the .NET integer
// types end.
[Flags]
internal enum ValueClasses : ulong
{
    None = 0,
    Nil = 1UL << 0,
    Boolean = 1UL << 1,
    ByteValue = 1UL << 2,
    ToSByte = 1UL << 3,
    ToByte = 1UL << 4,
    ToInt16 = 1UL << 5,
    ToUInt16 = 1UL << 6,
    ToInt32 = 1UL << 7,
    ToUInt32 = 1UL << 8,
    ToInt64 = 1UL << 9,
    PastInt64 = 1UL << 10,
    FromSByte = 1UL << 11,
    FromInt16 = 1UL << 12,
    FromInt32 = 1UL << 13,
    FromInt64 = 1UL << 14,
    BeforeInt64 = 1UL << 15,
    Ratio = 1UL << 16,
    Single = 1UL << 17,
    Double = 1UL << 18,
    Decimal = 1UL << 19,
    Char = 1UL << 20,
    String = 1UL << 21,
    Guid = 1UL << 22,
    DateTime = 1UL << 23,
    Keyword = 1UL << 24,
    Symbol = 1UL << 25,
    List = 1UL << 26,
    Vector = 1UL << 27,
    Set = 1UL << 28,
    Map = 1UL << 29,
    LazySeq = 1UL << 30,
    Array = 1UL << 31,
    Collection = 1UL << 32,
    Sequence = 1UL << 33,
    Closure = 1UL << 34,
    Record = 1UL << 35,
    Atom = 1UL << 36,
    TRef = 1UL << 37,
    Pid = 1UL << 38,
    Ref = 1UL << 39,
    Chan = 1UL << 40,
    Agent = 1UL << 41,
    Frame = 1UL << 42,
    GroupedFrame = 1UL << 43,
    Plan = 1UL << 44,
    NetObject = 1UL << 45,
    Queue = 1UL << 46,

    Everything = (1UL << 47) - 1,
    Callable = Closure | Keyword | Map | Set | Vector,
    Seqable = List | Vector | Set | Map | LazySeq | Array | Collection | Sequence | Record | Frame,

    // The classes up to DateTime, whose values are one thing with nothing in them.
    Scalars = (DateTime << 1) - 1,

    // What is neither nil nor a scalar.
    Composite = Everything & ~Nil & ~Scalars,

    // What a .NET type may take that no probe stands for.
    Held = NetObject | Array | Collection | LazySeq | Sequence | Record
}

internal static class Probes
{
    // Both ends of each band of numbers, and one or two of each other class that converts to something else.
    private static readonly ImmutableArray<(ValueClasses Class, SExprBase Value)> All = Made();

    private const ValueClasses Probed = ValueClasses.Everything & ~ValueClasses.Held;

    // The whole numbers of each band, which the probes hold as pairs of its ends.
    private static readonly ImmutableArray<(ValueClasses Class, BigInteger Least, BigInteger Most)> Bands =
    [
        .. All.Where(p => p.Value is IntValue or BigIntValue).Chunk(2)
            .Select(ends => (ends[0].Class, Of(ends[0].Value), Of(ends[1].Value)))
    ];

    // Held weakly, so that a program's own types are not kept alive.
    private static readonly ConditionalWeakTable<TypeExpr, Tuple<ValueClasses, ValueClasses>> Asked = [];

    private static ImmutableArray<(ValueClasses, SExprBase)> Made()
    {
        var made = ImmutableArray.CreateBuilder<(ValueClasses, SExprBase)>();
        void Add(ValueClasses of, params SExprBase[] values)
        {
            foreach (var value in values) made.Add((of, value));
        }

        void Whole(ValueClasses of, BigInteger least, BigInteger most) => Add(of, Number(least), Number(most));

        Add(ValueClasses.Nil, NilValue.Instance);
        Add(ValueClasses.Boolean, BooleanValue.True, BooleanValue.False);
        Add(ValueClasses.ByteValue, new ByteValue(0), new ByteValue(200));
        Whole(ValueClasses.ToSByte, 0, sbyte.MaxValue);
        Whole(ValueClasses.ToByte, sbyte.MaxValue + 1, byte.MaxValue);
        Whole(ValueClasses.ToInt16, byte.MaxValue + 1, short.MaxValue);
        Whole(ValueClasses.ToUInt16, short.MaxValue + 1, ushort.MaxValue);
        Whole(ValueClasses.ToInt32, ushort.MaxValue + 1, int.MaxValue);
        Whole(ValueClasses.ToUInt32, (long)int.MaxValue + 1, uint.MaxValue);
        Whole(ValueClasses.ToInt64, (long)uint.MaxValue + 1, long.MaxValue);
        Whole(ValueClasses.PastInt64, (BigInteger)long.MaxValue + 1, BigInteger.Pow(10, 40));
        Whole(ValueClasses.FromSByte, sbyte.MinValue, -1);
        Whole(ValueClasses.FromInt16, short.MinValue, sbyte.MinValue - 1);
        Whole(ValueClasses.FromInt32, int.MinValue, short.MinValue - 1);
        Whole(ValueClasses.FromInt64, long.MinValue, (long)int.MinValue - 1);
        Whole(ValueClasses.BeforeInt64, -BigInteger.Pow(10, 40), (BigInteger)long.MinValue - 1);
        Add(ValueClasses.Ratio, new RatioValue(1, 2));
        Add(ValueClasses.Single, new FloatValue(1.5f));
        Add(ValueClasses.Double, new DoubleValue(1.5), new DoubleValue(1e300));
        Add(ValueClasses.Decimal, new DecimalValue(1.5m));
        Add(ValueClasses.Char, new CharacterValue(new System.Text.Rune('a')));
        Add(ValueClasses.String, new StringValue(""), new StringValue("a"));
        Add(ValueClasses.Guid, new DotNetObject(System.Guid.Empty));
        Add(ValueClasses.DateTime, new DotNetObject(System.DateTime.UnixEpoch));
        Add(ValueClasses.Keyword, new KeywordValue("a"));
        Add(ValueClasses.Symbol, new Symbol("a"));
        Add(ValueClasses.List, Lispish.List.Empty);
        Add(ValueClasses.Vector, new VectorValue([]));
        Add(ValueClasses.Set, new SetValue([]));
        Add(ValueClasses.Map, new MapValue(ImmutableDictionary<SExprBase, SExprBase>.Empty));
        return made.ToImmutable();

        static SExprBase Number(BigInteger n) =>
            n >= long.MinValue && n <= long.MaxValue ? new IntValue((long)n) : new BigIntValue(n);
    }

    public static ValueClasses ClassOf(SExprBase value) => value switch
    {
        NilValue => ValueClasses.Nil,
        BooleanValue => ValueClasses.Boolean,
        global::Lispish.ByteValue => ValueClasses.ByteValue,
        IntValue n => BandOf(n.Value),
        BigIntValue n => BandOf(n.Value),
        RatioValue => ValueClasses.Ratio,
        FloatValue => ValueClasses.Single,
        DoubleValue => ValueClasses.Double,
        DecimalValue => ValueClasses.Decimal,
        CharacterValue => ValueClasses.Char,
        StringValue => ValueClasses.String,
        KeywordValue => ValueClasses.Keyword,
        global::Lispish.Symbol => ValueClasses.Symbol,
        _ => ValueClasses.Everything & ~ValueClasses.Nil
    };

    private static ValueClasses BandOf(BigInteger n)
    {
        foreach (var (of, least, most) in Bands)
            if (n >= least && n <= most)
                return of;
        return n < 0 ? ValueClasses.BeforeInt64 : ValueClasses.PastInt64;
    }

    private static BigInteger Of(SExprBase value) => value is IntValue i ? i.Value : ((BigIntValue)value).Value;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Tuple<ValueClasses, ValueClasses>>
        BuiltIns = new(StringComparer.Ordinal);

    // The classes of which some value, and those of which every value, is of a type that the run judges by the value alone.
    public static (ValueClasses Some, ValueClasses Every) Of(TypeExpr type)
    {
        // A built-in name is written afresh by many who ask, so it is kept by the name.
        var (some, every) = type is NamedType { Arguments.Count: 0, Declared: null } named && BuiltInType.All.ContainsKey(named.Name)
            ? BuiltIns.GetOrAdd(named.Name, static (_, asked) => Ask(asked), type)
            : Asked.GetValue(type, Ask);
        return (some, every);
    }

    private static Tuple<ValueClasses, ValueClasses> Ask(TypeExpr type)
    {
        var some = ValueClasses.None;
        var refused = ValueClasses.None;
        foreach (var (of, value) in All)
        {
            if (Admit.Accepts(value, type)) some |= of;
            else refused |= of;
        }

        return Tuple.Create(some, some & ~refused & Probed);
    }
}
