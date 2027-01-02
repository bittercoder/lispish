namespace Lispish;

/// <summary>A type a method parameter can be specialised on. Types are compared by reference.</summary>
public abstract class LispType(string name)
{
    public string Name { get; } = name;
}

/// <summary>One of the types every program has.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed class BuiltinType : LispType
{
    private static readonly Dictionary<string, BuiltinType> ByName = new();

    public static readonly BuiltinType Byte = Add("byte");
    public static readonly BuiltinType Int = Add("int");
    public static readonly BuiltinType BigInt = Add("bigint");
    public static readonly BuiltinType Decimal = Add("decimal");
    public static readonly BuiltinType Ratio = Add("ratio");
    public static readonly BuiltinType Float = Add("float");
    public static readonly BuiltinType Double = Add("double");
    public static readonly BuiltinType String = Add("string");
    public static readonly BuiltinType Char = Add("char");
    public static readonly BuiltinType Symbol = Add("symbol");
    public static readonly BuiltinType Keyword = Add("keyword");
    public static readonly BuiltinType Boolean = Add("boolean");
    public static readonly BuiltinType Nil = Add("nil");
    public static readonly BuiltinType List = Add("list");
    public static readonly BuiltinType LazySeq = Add("lazy-seq");
    public static readonly BuiltinType Vector = Add("vector");
    public static readonly BuiltinType HashMap = Add("hash-map");
    public static readonly BuiltinType Set = Add("set");
    public static readonly BuiltinType Frame = Add("frame");
    public static readonly BuiltinType Atom = Add("atom");
    public static readonly BuiltinType TRef = Add("tref");
    public static readonly BuiltinType Function = Add("function");
    public static readonly BuiltinType Pid = Add("pid");
    public static readonly BuiltinType Ref = Add("ref");
    public static readonly BuiltinType Enumerable = Add("enumerable");

    private BuiltinType(string name) : base(name)
    {
    }

    private static BuiltinType Add(string name) => ByName[name] = new BuiltinType(name);

    public static IEnumerable<string> Names => ByName.Keys;

    public static bool TryFind(string name, out BuiltinType type) => ByName.TryGetValue(name, out type!);

    // The type that extend knows the values of a .NET type by, or null for one that it has no name for.
    internal static BuiltinType? OfDotNet(System.Type type) =>
        type == typeof(string) ? String
        : type == typeof(bool) ? Boolean
        : type == typeof(char) || type == typeof(System.Text.Rune) ? Char
        : type == typeof(byte) ? Byte
        : type == typeof(long) || type == typeof(int) || type == typeof(short) || type == typeof(sbyte)
          || type == typeof(ushort) || type == typeof(uint) ? Int
        : type == typeof(ulong) || type == typeof(System.Numerics.BigInteger) ? BigInt
        : type == typeof(float) ? Float
        : type == typeof(double) ? Double
        : type == typeof(decimal) ? Decimal
        : type == typeof(RatioValue) ? Ratio
        : typeof(System.Collections.IEnumerable).IsAssignableFrom(type) ? Enumerable
        : null;

    /// <summary>
    /// The type of a value. Null for a value of a type that has no name, which only unspecialised parameters accept.
    /// </summary>
    public static LispType? Of(SExprBase value) => value switch
    {
        RecordValue record => record.Type,
        ByteValue => Byte,
        IntValue { Size: IntSize.Byte } => Byte,
        IntValue => Int,
        BigIntValue => BigInt,
        DecimalValue => Decimal,
        RatioValue => Ratio,
        FloatValue => Float,
        DoubleValue => Double,
        StringValue => String,
        CharacterValue => Char,
        Lispish.Symbol => Symbol,
        KeywordValue => Keyword,
        PidValue => Pid,
        RefValue => Ref,
        BooleanValue => Boolean,
        DotNetObject { Value: System.Collections.IEnumerable } => Enumerable,
        NilValue => Nil,
        Lispish.List => List,
        // cons in front of a lazy sequence gives another sequence that is produced on demand
        Lispish.LazySeq or ConsSequence => LazySeq,
        VectorValue or VectorTail => Vector,
        AtomCell => Atom,
        TRefCell => TRef,
        MapValue => HashMap,
        SetValue => Set,
        FrameValue => Frame,
        FrameRows => LazySeq,
        BuiltinFunction or ClosureValue or GenericFunction => Function,
        _ => null // protocols and other .NET objects
    };
}
