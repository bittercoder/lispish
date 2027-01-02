using System.Collections;
using System.Numerics;
using System.Globalization;
using System.Text;

namespace Lispish;

// A whole number that stays in the range of a type, such as Int32. None is an Integer, which has no range.
internal enum IntSize : byte { None, SByte, Byte, Int16, UInt16, Int32, UInt32, Int64 }

[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record IntValue(long Value) : AtomBase
{
    internal override string KindName => KindNames.Integer;

    // The size that a cast or a declared type gave it. It is no part of the value: an Int32 of 30 equals 30.
    internal IntSize Size { get; init; }

    /// <summary>Whether the two are the same number, whatever size either has.</summary>
    public bool Equals(IntValue? other) => other is not null && Value == other.Value;

    /// <inheritdoc/>
    public override int GetHashCode() => Value.GetHashCode();

    public override string ToSyntax() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Arbitrary-precision integer. Always written with an <c>N</c> suffix, so it is distinct from <see cref="IntValue"/>.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record BigIntValue(BigInteger Value) : AtomBase
{
    internal override string KindName => KindNames.Integer;

    public override string ToSyntax() => Value.ToString(CultureInfo.InvariantCulture) + "N";
}

/// <summary>
/// An exact fraction, always in lowest terms with a denominator greater than one. Create with
/// <see cref="Numbers.Ratio"/>, which reduces the fraction and collapses whole numbers to integers.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record RatioValue : AtomBase, IFormattable
{
    internal override string KindName => KindNames.Ratio;

    public BigInteger Numerator { get; }
    public BigInteger Denominator { get; }

    internal RatioValue(BigInteger numerator, BigInteger denominator)
    {
        Numerator = numerator;
        Denominator = denominator;
    }

    // String.Format with a format such as N2 shows the value as a double, and without one as the fraction.
    public string ToString(string? format, IFormatProvider? provider) => string.IsNullOrEmpty(format)
        ? ToSyntax()
        : Numbers.RatioToDouble(Numerator, Denominator).ToString(format, provider);

    public override string ToSyntax() =>
        Numerator.ToString(CultureInfo.InvariantCulture) + "/" + Denominator.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Base-10 decimal, written with an <c>M</c> suffix. Backed by <see cref="decimal"/> (28-29 significant digits).</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record DecimalValue(decimal Value) : AtomBase
{
    internal override string KindName => KindNames.Decimal;

    public override string ToSyntax() => Value.ToString(CultureInfo.InvariantCulture) + "M";
}

[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record StringValue(string Value) : AtomBase
{
    internal override string KindName => KindNames.String;

    public override string ToSyntax()
    {
        var sb = new StringBuilder("\"");
        for (var i = 0; i < Value.Length; i++)
        {
            var c = Value[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case var high when char.IsHighSurrogate(high) && i + 1 < Value.Length && char.IsLowSurrogate(Value[i + 1]):
                    sb.Append(high).Append(Value[++i]); // a valid pair is written as-is
                    break;
                case var other when char.IsControl(other) || char.IsSurrogate(other):
                    sb.Append("\\u").Append(((int)other).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default: sb.Append(c); break;
            }
        }
        return sb.Append('"').ToString();
    }
}

[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record FloatValue(float Value) : AtomBase
{
    internal override string KindName => KindNames.Single;

    // There is no literal for a float that isn't finite, so it is written as the double is.
    public override string ToSyntax() => float.IsFinite(Value)
        ? Value.ToString("R", CultureInfo.InvariantCulture) + "f"
        : new DoubleValue(Value).ToSyntax();
}

/// <summary>The default fractional type: <c>1.5</c>, <c>2.0</c>, <c>1e3</c>, <c>##NaN</c>, <c>##Inf</c>, <c>##-Inf</c>.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record DoubleValue(double Value) : AtomBase
{
    internal override string KindName => KindNames.Double;

    public override string ToSyntax()
    {
        if (double.IsNaN(Value)) return "##NaN";
        if (double.IsPositiveInfinity(Value)) return "##Inf";
        if (double.IsNegativeInfinity(Value)) return "##-Inf";

        // "R" gives the shortest string that round-trips; it may use exponent form (1E+20), which reads back as a double.
        var text = Value.ToString("R", CultureInfo.InvariantCulture);
        // Without a point or exponent this would read back as an integer.
        return text.AsSpan().IndexOfAny('.', 'E') >= 0 ? text : text + ".0";
    }
}

[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record ByteValue(byte Value) : AtomBase
{
    internal override string KindName => KindNames.Byte;

    public override string ToSyntax() => Value.ToString(CultureInfo.InvariantCulture) + "b";
}

/// <summary>A single Unicode code point, so characters outside the Basic Multilingual Plane (such as emoji) work.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record CharacterValue(Rune Value) : AtomBase
{
    internal override string KindName => KindNames.Character;

    public override string ToSyntax() => Value.Value switch
    {
        ' ' => @"\space",
        '\n' => @"\newline",
        '\t' => @"\tab",
        '\r' => @"\return",
        '\0' => @"\nul",
        _ when Rune.IsControl(Value) || Rune.IsWhiteSpace(Value) =>
            @"\x" + Value.Value.ToString("x", CultureInfo.InvariantCulture),
        _ => @"\" + Value
    };
}

/// <summary>
/// A symbol. Names are case-sensitive. Package-qualified symbols use Common Lisp syntax: <c>pkg:name</c> for an
/// external symbol and <c>pkg::name</c> when <see cref="IsInternal"/> is set.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record Symbol : AtomBase
{
    public Symbol(string Name) : this(Name, null, false)
    {
    }

    public Symbol(string Name, string? Package) : this(Name, Package, false)
    {
    }

    public Symbol(string Name, string? Package, bool IsInternal) =>
        (this.Name, this.Package, this.IsInternal) = (Name, Package, IsInternal);

    public string Name { get; init; }

    public string? Package { get; init; }

    public bool IsInternal { get; init; }

    internal override string KindName => KindNames.Symbol;

    // The evaluator's cached global binding, or the template the symbol was written in. One field for both keeps parsed
    // symbols small. Not part of equality.
    internal object? Link;

    // What the evaluator knows this name by, once it has headed a list. It fits beside IsInternal, and is not part of
    // the symbol's value either. A copy made by "with" may have another name, so starts without it.
    internal int FormId;

    private Symbol(Symbol original) : base(original)
    {
        Name = original.Name;
        Package = original.Package;
        IsInternal = original.IsInternal;
        Link = (original.Link as ICopiedLink)?.Copy();
    }

    public bool Equals(Symbol? other) =>
        other is not null && Name == other.Name && Package == other.Package && IsInternal == other.IsInternal;

    public override int GetHashCode() => HashCode.Combine(Name, Package, IsInternal);

    public override string ToSyntax() => Package is null ? Name : Package + (IsInternal ? "::" : ":") + Name;
}

/// <summary>A self-evaluating name written with a leading colon, such as <c>:a</c>. <see cref="Name"/> excludes the colon.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record KeywordValue(string Name) : AtomBase
{
    internal override string KindName => KindNames.Keyword;

    public override string ToSyntax() => ":" + Name;
}

/// <summary>The <c>nil</c> value. It is distinct from the empty list <c>()</c>, as in Clojure.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record NilValue : AtomBase
{
    internal override string KindName => KindNames.Nil;

    public static readonly NilValue Instance = new();

    private NilValue()
    {
    }

    public override string ToSyntax() => "nil";
}

/// <summary><c>true</c> or <c>false</c>.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record BooleanValue(bool Value) : AtomBase
{
    internal override string KindName => KindNames.Boolean;

    public static readonly BooleanValue True = new(true);
    public static readonly BooleanValue False = new(false);

    public override string ToSyntax() => Value ? "true" : "false";
}

/// <summary>
/// An immutable linked list. A list is either empty, or a <see cref="First"/> item followed by the
/// <see cref="Rest"/>, which is another list. Adding to the front therefore shares the existing list.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record List : SExprBase, IReadOnlyCollection<SExprBase>, ISequence
{
    internal override string KindName => KindNames.List;

    /// <summary>The empty list that ends every other list. It has no source position.</summary>
    public static readonly List Empty = new();

    private readonly SExprBase? _first;
    private readonly List? _rest;

    /// <summary>A list of the given items, in order.</summary>
    public List(params SExprBase[] items)
    {
        if (items.Length == 0) return;
        var rest = Empty;
        for (var i = items.Length - 1; i > 0; i--) rest = Cons(items[i], rest);
        _first = items[0];
        _rest = rest;
        Count = items.Length;
    }

    private List(SourcePosition position, SExprBase first, List rest)
    {
        Position = position;
        _first = first;
        _rest = rest;
        Count = rest.Count + 1;
    }

    /// <summary>A new list with <paramref name="first"/> in front of <paramref name="rest"/>.</summary>
    public static List Cons(SExprBase first, List rest) => new(default, first, rest);

    /// <summary>The same, saying where in the source the list starts.</summary>
    public static List Cons(SExprBase first, List rest, SourcePosition position) => new(position, first, rest);

    /// <summary>The number of items. Each cell records it, so this does not walk the list.</summary>
    public int Count { get; }

    // The type that this item and all after it were found to fit, so that they are not checked again.
    internal object? Checked;

    public bool IsEmpty => _rest is null;

    /// <exception cref="InvalidOperationException">The list is empty.</exception>
    public SExprBase First => _first ?? throw new InvalidOperationException("An empty list has no first item");

    /// <exception cref="InvalidOperationException">The list is empty.</exception>
    public List Rest => _rest ?? throw new InvalidOperationException("An empty list has no rest");

    /// <summary>The item at <paramref name="index"/>. This walks the list, so enumerate instead of indexing in a loop.</summary>
    public SExprBase this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            var list = this;
            for (; index > 0; index--) list = list.Rest;
            return list.First;
        }
    }

    bool ISequence.TryUncons(out SExprBase first, out ISequence rest)
    {
        (first, rest) = IsEmpty ? (null!, Empty) : (First, Rest);
        return !IsEmpty;
    }

    public Enumerator GetEnumerator() => new(this);
    IEnumerator<SExprBase> IEnumerable<SExprBase>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Walks a list without allocating, when used directly by <c>foreach</c>.</summary>
    public struct Enumerator(List list) : IEnumerator<SExprBase>
    {
        private List _next = list;

        public SExprBase Current { get; private set; } = null!;
        readonly object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            if (_next.IsEmpty) return false;
            Current = _next.First;
            _next = _next.Rest;
            return true;
        }

        public void Reset() => throw new NotSupportedException();
        public readonly void Dispose()
        {
        }
    }

    // Equality, hashing and printing loop along the list, so its length is not limited by the stack.
    public bool Equals(List? other)
    {
        if (other is null || other.Count != Count) return false;
        var (a, b) = (this, other);
        while (!a.IsEmpty && !ReferenceEquals(a, b))
        {
            if (!Sequences.AreEqual(a.First, b.First)) return false;
            (a, b) = (a.Rest, b.Rest);
        }

        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in this) hash.Add(item is ISequence ? Sequences.HashCodeOfAny : item.GetHashCode());
        return hash.ToHashCode();
    }

    public override string ToSyntax()
    {
        if (ReaderFunction.Written(this) is { } function) return function;

        // (quote x) is written 'x, and so on, which reads back as the same list.
        if (Count == 2 && First is Symbol { Package: null } head && QuotePrefix(head.Name) is { } prefix)
        {
            var inner = this[1].ToSyntax();
            // "~@x" would read back as unquote-splicing, so (unquote @x) keeps its long form.
            if (!(prefix == "~" && inner.StartsWith('@')))
                return prefix + inner;
        }

        var text = new StringBuilder("(");
        foreach (var item in this)
        {
            if (text.Length > 1) text.Append(' ');
            text.Append(item.ToSyntax());
        }

        return text.Append(')').ToString();
    }

    internal static string? QuotePrefix(string name) => name switch
    {
        "quote" => "'",
        "quasiquote" => "`",
        "unquote" => "~",
        "unquote-splicing" => "~@",
        _ => null
    };
}

public abstract record AtomBase : SExprBase
{
    private protected AtomBase()
    {
    }
}

/// <summary>Helpers for building canonical numeric values.</summary>
public static class Numbers
{
    private static readonly ByteValue[] Bytes = Enumerable.Range(0, 256).Select(n => new ByteValue((byte)n)).ToArray();

    /// <summary>The <see cref="ByteValue"/> for a byte, shared since it is immutable.</summary>
    public static ByteValue Byte(byte value) => Bytes[value];

    // 53 is the significand bits of a double, and -1074 the exponent of the lowest bit of a subnormal.
    internal static double RatioToDouble(BigInteger numerator, BigInteger denominator) =>
        RoundRatio(numerator, denominator, 53, -1074);

    // Rounds numerator/denominator, for a positive denominator, to the given binary precision. The parts can't be
    // converted separately: both may be out of range when their quotient is not.
    internal static double RoundRatio(
        BigInteger numerator, BigInteger denominator, int significandBits, int smallestExponent)
    {
        if (numerator.IsZero) return 0;
        var n = BigInteger.Abs(numerator);
        var d = denominator;

        // Scale by a power of two so the integer quotient has a few more bits than the result keeps.
        var shift = significandBits + 2 - (int)(n.GetBitLength() - d.GetBitLength());
        if (shift >= 0) n <<= shift;
        else d <<= -shift;
        var quotient = BigInteger.DivRem(n, d, out var remainder);

        // Drop the extra bits (more of them for a subnormal), rounding on what is dropped and the remainder.
        var drop = Math.Max((int)quotient.GetBitLength() - significandBits, shift + smallestExponent);
        var kept = quotient >> drop;
        var dropped = quotient - (kept << drop);
        var half = BigInteger.One << (drop - 1);
        if (dropped > half || (dropped == half && (!remainder.IsZero || !kept.IsEven))) kept++;

        var magnitude = Math.ScaleB((double)kept, drop - shift); // infinity if too large
        return numerator.Sign < 0 ? -magnitude : magnitude;
    }

    private const int MinCached = -128, MaxCached = 1023;

    private static readonly IntValue[] SmallInts = Enumerable.Range(MinCached, MaxCached - MinCached + 1)
        .Select(n => new IntValue(n)).ToArray();

    /// <summary>An <see cref="IntValue"/>, shared for small values since they are immutable and very common.</summary>
    public static IntValue Int(long value) =>
        value is >= MinCached and <= MaxCached ? SmallInts[value - MinCached] : new IntValue(value);

    /// <summary>An <see cref="IntValue"/> when the value fits in a <c>long</c>, otherwise a <see cref="BigIntValue"/>.</summary>
    public static AtomBase Integer(BigInteger value) =>
        value >= long.MinValue && value <= long.MaxValue ? Int((long)value) : new BigIntValue(value);

    /// <summary>
    /// A reduced fraction: <c>4/2</c> becomes the integer 2 and <c>2/-4</c> becomes <c>-1/2</c>.
    /// </summary>
    /// <exception cref="DivideByZeroException">The denominator is zero.</exception>
    public static AtomBase Ratio(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.IsZero) throw new DivideByZeroException("Ratio denominator is zero");
        if (denominator.Sign < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }

        var gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
        if (!gcd.IsOne)
        {
            numerator /= gcd;
            denominator /= gcd;
        }

        return denominator.IsOne ? Integer(numerator) : new RatioValue(numerator, denominator);
    }
}

/// <summary>
/// Where a node starts in the source text: a 1-based line and a 1-based column counted in UTF-16 code units
/// (so a character outside the Basic Multilingual Plane occupies two columns). The default value, with line 0,
/// means the position is unknown, as for nodes that were built by hand rather than parsed.
/// </summary>
public readonly record struct SourcePosition
{
    // The column and the file share an int, so that a position stays the size of two. That has room for the low bits of
    // the file's number; the rest are above the line, where there is room to spare.
    private const int ColumnBits = 21;
    private const int FileBits = 32 - ColumnBits;
    private const int PageShift = 29;
    private const int MaxLine = (1 << PageShift) - 1;
    private const int MaxFiles = 1 << (FileBits + 31 - PageShift);
    private const int PageMask = (MaxFiles - 1) >> FileBits;

    // Taken from the column, which is therefore recorded only up to half of what its bits would hold.
    private const int HeldInStringBit = 1 << (ColumnBits - 1);
    private const int MaxColumn = HeldInStringBit - 1;

    // Text in no file, such as a REPL entry, has this as the low bits, and its number above the line in place of those.
    private const int EntryFile = (1 << FileBits) - 1;
    private const int LineBits = 12;
    internal const int MaxEntry = (1 << (31 - LineBits)) - 1;

    // A file that has changed is another source, as positions in the old one still have the old text.
    private static readonly System.Collections.Generic.List<SourceText> Files = [new("", "")];
    // Files that ship inside the assembly are numbered from here, so that a position in one is told apart by its number
    // alone. Errors treat such a position as unknown, as they always have for the core library, but it is still a place.
    private const int EmbeddedFrom = EntryFile - 255;
    // The libraries a program can require have the last of those numbers, to be told from the core.
    private const int LibraryFrom = EntryFile - 32;
    private static readonly System.Collections.Generic.List<SourceText> EmbeddedFiles = [];
    private static readonly System.Collections.Generic.List<SourceText> LibraryFiles = [];
    private int RawLine { get; init; }
    private int ColumnAndFile { get; init; }

    public SourcePosition(int line, int column) : this(line, column, 0)
    {
    }

    private SourcePosition(int line, int column, int file)
    {
        var low = file & EntryFile;
        RawLine = low == EntryFile ? line : Math.Min(line, MaxLine) | file >> FileBits << PageShift;
        ColumnAndFile = Math.Min(column, MaxColumn) | low << ColumnBits;
    }

    private int LowFile => ColumnAndFile >>> ColumnBits;
    private int FileId => LowFile == EntryFile ? EntryFile : LowFile | (RawLine >>> PageShift & PageMask) << FileBits;
    private bool InAssembly => FileId is >= EmbeddedFrom and < EntryFile;

    public int Line => LowFile == EntryFile ? RawLine & ((1 << LineBits) - 1) : RawLine & MaxLine;
    public int Column => ColumnAndFile & MaxColumn;

    /// <summary>The number of the text in no file that this is in, or 0.</summary>
    internal int Entry => FileId == EntryFile ? (RawLine >>> LineBits) & MaxEntry : 0;

    /// <summary>The file the code was read from, if it was read from one.</summary>
    public string? File => InAssembly ? null : FileSource?.Name;

    /// <summary>
    /// What names the source text this is a place in, for a debugger: a file's path, or an id for a file
    /// that ships in an assembly. Null for text in no file.
    /// </summary>
    public string? SourceId => FileSource?.Name;

    internal SourceText? FileSource
    {
        get
        {
            var id = FileId;
            if (id is 0 or EntryFile) return null;
            if (InAssembly && id >= LibraryFrom)
                lock (LibraryFiles) return LibraryFiles[id - LibraryFrom];
            if (InAssembly)
                lock (EmbeddedFiles) return EmbeddedFiles[id - EmbeddedFrom];
            lock (Files) return Files[id];
        }
    }

    /// <summary>
    /// A position in a file that <see cref="Intern"/> numbered, or in an entry of the source store. A line too
    /// far down an entry to be recorded with its number is left without it.
    /// </summary>
    internal static SourcePosition At(int line, int column, int file, int entry)
    {
        return entry > 0 && line < 1 << LineBits
            ? new SourcePosition(entry << LineBits | line, column, EntryFile)
            : new SourcePosition(line, column, file);
    }

    /// <summary>
    /// Whether this is the place of a string that holds code, given to the code, which is therefore not written here
    /// for a fix or a correction to change.
    /// </summary>
    internal bool IsHeldInString => (ColumnAndFile & HeldInStringBit) != 0;

    internal SourcePosition HeldInString() => this with { ColumnAndFile = ColumnAndFile | HeldInStringBit };

    private int PlaceColumnAndFile => ColumnAndFile & ~HeldInStringBit;

    /// <summary>Whether two positions are the same place, whether or not a string holds it.</summary>
    public bool Equals(SourcePosition other) => RawLine == other.RawLine && PlaceColumnAndFile == other.PlaceColumnAndFile;

    /// <summary>A hash of the place.</summary>
    public override int GetHashCode() => HashCode.Combine(RawLine, PlaceColumnAndFile);

    /// <summary>Makes a file's text known to positions once, for every node in it to use.</summary>
    /// <returns>Its number, or 0 when there is no room for another file, so that its positions have no file.</returns>
    internal static int Intern(string file, string text)
    {
        lock (Files)
        {
            var known = -1;
            for (var i = Files.Count - 1; i > 0; i--)
            {
                if (Files[i].Name != file) continue;
                if (Files[i].Text == text) return i;
                known = i;
            }

            // The numbers of the files in the assembly, and those that would read as an entry's, are passed over.
            while (Files.Count is >= EmbeddedFrom and <= EntryFile || (Files.Count & EntryFile) == EntryFile)
                Files.Add(Files[0]);

            if (Files.Count < MaxFiles)
            {
                Files.Add(new SourceText(file, text));
                return Files.Count - 1;
            }

            // With no room for this text, the file is still named, but shows none rather than the wrong one.
            if (known < 0) return 0;
            Files[known] = new SourceText(file, "");
            return known;
        }
    }

    /// <summary>The text last made known for a file by <see cref="Intern"/>, or null if none has been.</summary>
    internal static SourceText? Loaded(string file)
    {
        lock (Files) return Files.FindLast(f => f.Name == file);
    }

    /// <summary>
    /// Makes the text of a file that ships inside the assembly known, once, for the positions in it to use. Its
    /// positions are places that a debugger can stop at, but are unknown to errors, which report where the program
    /// called into it.
    /// </summary>
    /// <returns>Its number, or 0 when there is no room for another, so that its positions are not places at all.</returns>
    internal static int InternEmbedded(string id, string text) =>
        InternEmbedded(EmbeddedFiles, EmbeddedFrom, LibraryFrom, id, text);

    /// <summary>As <see cref="InternEmbedded(string, string)"/>, for a library that a program can require.</summary>
    internal static int InternLibrary(string id, string text) =>
        InternEmbedded(LibraryFiles, LibraryFrom, EntryFile, id, text);

    private static int InternEmbedded(
        System.Collections.Generic.List<SourceText> files, int from, int below, string id, string text)
    {
        lock (files)
        {
            for (var i = files.Count - 1; i >= 0; i--)
                if (files[i].Name == id && files[i].Text == text) return from + i;
            if (files.Count >= below - from) return 0;
            files.Add(new SourceText(id, text));
            return from + files.Count - 1;
        }
    }

    /// <summary>Another place in the same source.</summary>
    internal SourcePosition Moved(int line, int column) =>
        new SourcePosition(FileId == EntryFile ? line | Entry << LineBits : line, column, FileId);

    /// <summary>The same place, in a file that <see cref="Intern"/> gave a number.</summary>
    internal SourcePosition In(int file) => new SourcePosition(Line, Column, file);

    /// <summary>Whether this is a place in the program written, as errors show it. Code that ships in the assembly is not.</summary>
    public bool IsKnown => Line > 0 && !InAssembly;

    /// <summary>Whether this is a place in a library that a program can require.</summary>
    internal bool InLibrary => Line > 0 && InAssembly && FileId >= LibraryFrom;

    /// <summary>Whether this is a place in some source text, embedded in the assembly or not. A debugger can stop at one.</summary>
    public bool HasLocation => Line > 0;

    public override string ToString() => IsKnown ? $"{Line}:{Column}" : "unknown";
}

// Implemented by a symbol link that a copy of the symbol keeps.
internal interface ICopiedLink
{
    object Copy();
}

public abstract record SExprBase
{
    private protected SExprBase()
    {
    }

    // What errors call the kind of value. Being abstract and internal, it also keeps other assemblies from deriving.
    internal abstract string KindName { get; }

    // False for a record that is not a sequence, although every record implements ISequence.
    internal virtual bool MayBeSequence => true;

    // Overridden by frames, which compare without reading their rows. Null means compare item by item.
    internal virtual bool? SameRowsAs(SExprBase other) => null;

    // Overridden by evaluator types that serialize as data. False means LispJson writes the value.
    internal virtual bool TryWriteJson(System.Text.Json.Utf8JsonWriter writer, System.Text.Json.JsonSerializerOptions options) =>
        false;

    // The text of a key that JSON writes as a string, where that is not what the value prints as.
    internal virtual string? JsonKey(System.Text.Json.JsonSerializerOptions options) => null;

    /// <summary>
    /// Where this node starts in the source. Lists start at their <c>(</c>, quote forms at their prefix character
    /// (and the synthesized <c>quote</c> symbol shares that position), and everything else at its first character.
    /// It is not part of equality: two nodes with the same content are equal wherever they came from.
    /// </summary>
    public SourcePosition Position { get; init; }

    public abstract string ToSyntax();

    /// <summary>False for <c>false</c> and <c>nil</c>, and true for every other value.</summary>
    public bool IsTruthy => this is not (NilValue or BooleanValue { Value: false });

    // .NET methods format what they are given with this. It is sealed, as each record would otherwise make its own,
    // which shows what Lispish is made of.
    public sealed override string ToString() => ToSyntax();

    // Equality deliberately ignores Position. Derived records' generated equality calls this and then compares
    // their own members.
    public virtual bool Equals(SExprBase? other) => other is not null && EqualityContract == other.EqualityContract;

    public override int GetHashCode() => EqualityContract.GetHashCode();
}
