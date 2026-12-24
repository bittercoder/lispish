using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lispish;

/// <summary>
/// The loops over spans that work on a vector of values at once, each with a plain loop for what is left at the end,
/// which does all of it where the machine has no SIMD (try DOTNET_EnableHWIntrinsic=0). They give exactly what one value
/// at a time gives, so doubles are never added in another order than the rows are in.
///
/// Vector&lt;T&gt; is as wide as the machine's usual vector: 128 bits on Arm and in a browser, 256 on most x64. Where an
/// operand is a span of one value, that value is used for every row.
///
/// A browser interprets the program, where narrowing vectors and converting them cost more than the plain loop (timed
/// at twice as long for a comparison), so those two are not used there. The others are faster there too.
/// </summary>
internal static class FrameSimd
{
    // Which side of an operation is one value for every row. The JIT makes a loop for each, with no test left in it.
    private interface ISide
    {
        static abstract bool One { get; }
    }

    private readonly struct Each : ISide
    {
        public static bool One => false;
    }

    private readonly struct Same : ISide
    {
        public static bool One => true;
    }

    // ---- arithmetic on doubles

    private interface IArithmetic
    {
        static abstract double Apply(double a, double b);
        static abstract Vector<double> Apply(Vector<double> a, Vector<double> b);
    }

    private readonly struct Adding : IArithmetic
    {
        public static double Apply(double a, double b) => a + b;
        public static Vector<double> Apply(Vector<double> a, Vector<double> b) => a + b;
    }

    private readonly struct Subtracting : IArithmetic
    {
        public static double Apply(double a, double b) => a - b;
        public static Vector<double> Apply(Vector<double> a, Vector<double> b) => a - b;
    }

    private readonly struct Multiplying : IArithmetic
    {
        public static double Apply(double a, double b) => a * b;
        public static Vector<double> Apply(Vector<double> a, Vector<double> b) => a * b;
    }

    private readonly struct Dividing : IArithmetic
    {
        public static double Apply(double a, double b) => a / b;
        public static Vector<double> Apply(Vector<double> a, Vector<double> b) => a / b;
    }

    public static void Arithmetic(
        FrameArithmetic op, ReadOnlySpan<double> a, ReadOnlySpan<double> b, Span<double> result)
    {
        switch (op)
        {
            case FrameArithmetic.Add: Sides<Adding>(a, b, result); break;
            case FrameArithmetic.Subtract: Sides<Subtracting>(a, b, result); break;
            case FrameArithmetic.Multiply: Sides<Multiplying>(a, b, result); break;
            default: Sides<Dividing>(a, b, result); break;
        }
    }

    private static void Sides<TOp>(ReadOnlySpan<double> a, ReadOnlySpan<double> b, Span<double> result)
        where TOp : struct, IArithmetic
    {
        if (a.Length != result.Length) Doubles<TOp, Same, Each>(a, b, result);
        else if (b.Length != result.Length) Doubles<TOp, Each, Same>(a, b, result);
        else Doubles<TOp, Each, Each>(a, b, result);
    }

    private static void Doubles<TOp, TA, TB>(ReadOnlySpan<double> a, ReadOnlySpan<double> b, Span<double> result)
        where TOp : struct, IArithmetic where TA : struct, ISide where TB : struct, ISide
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated && result.Length > 0)
        {
            ref var x = ref MemoryMarshal.GetReference(a);
            ref var y = ref MemoryMarshal.GetReference(b);
            ref var to = ref MemoryMarshal.GetReference(result);
            var one = new Vector<double>(x);
            var other = new Vector<double>(y);
            var width = Vector<double>.Count;
            // Four at a time, so that the processor has more than one to be getting on with.
            for (; i <= result.Length - 4 * width; i += 4 * width)
            for (var at = i; at < i + 4 * width; at += width)
            {
                TOp.Apply(TA.One ? one : Vector.LoadUnsafe(ref x, (nuint)at),
                    TB.One ? other : Vector.LoadUnsafe(ref y, (nuint)at)).StoreUnsafe(ref to, (nuint)at);
            }
        }

        for (; i < result.Length; i++) result[i] = TOp.Apply(a[TA.One ? 0 : i], b[TB.One ? 0 : i]);
    }

    // ---- arithmetic on longs, which says when a result did not fit

    /// <summary>False where a sum or a difference does not fit a long.</summary>
    public static bool Add(ReadOnlySpan<long> a, ReadOnlySpan<long> b, Span<long> result) =>
        a.Length != result.Length ? Add<Same, Each>(a, b, result)
        : b.Length != result.Length ? Add<Each, Same>(a, b, result)
        : Add<Each, Each>(a, b, result);

    public static bool Subtract(ReadOnlySpan<long> a, ReadOnlySpan<long> b, Span<long> result) =>
        a.Length != result.Length ? Subtract<Same, Each>(a, b, result)
        : b.Length != result.Length ? Subtract<Each, Same>(a, b, result)
        : Subtract<Each, Each>(a, b, result);

    // A sum overflows where both of what were added differ in sign from it.
    private static bool Add<TA, TB>(ReadOnlySpan<long> a, ReadOnlySpan<long> b, Span<long> result)
        where TA : struct, ISide where TB : struct, ISide
    {
        var i = 0;
        long overflow = 0;
        if (Vector.IsHardwareAccelerated && result.Length > 0)
        {
            ref var x = ref MemoryMarshal.GetReference(a);
            ref var y = ref MemoryMarshal.GetReference(b);
            ref var to = ref MemoryMarshal.GetReference(result);
            var one = new Vector<long>(x);
            var other = new Vector<long>(y);
            var seen = Vector<long>.Zero;
            for (; i <= result.Length - Vector<long>.Count; i += Vector<long>.Count)
            {
                var left = TA.One ? one : Vector.LoadUnsafe(ref x, (nuint)i);
                var right = TB.One ? other : Vector.LoadUnsafe(ref y, (nuint)i);
                var value = left + right;
                seen |= (left ^ value) & (right ^ value);
                value.StoreUnsafe(ref to, (nuint)i);
            }

            if (Vector.LessThanAny(seen, Vector<long>.Zero)) overflow = -1;
        }

        for (; i < result.Length; i++)
        {
            var (left, right) = (a[TA.One ? 0 : i], b[TB.One ? 0 : i]);
            var value = unchecked(left + right);
            overflow |= (left ^ value) & (right ^ value);
            result[i] = value;
        }

        return overflow >= 0;
    }

    // A difference overflows where the two differ in sign, and the result differs in sign from the first.
    private static bool Subtract<TA, TB>(ReadOnlySpan<long> a, ReadOnlySpan<long> b, Span<long> result)
        where TA : struct, ISide where TB : struct, ISide
    {
        var i = 0;
        long overflow = 0;
        if (Vector.IsHardwareAccelerated && result.Length > 0)
        {
            ref var x = ref MemoryMarshal.GetReference(a);
            ref var y = ref MemoryMarshal.GetReference(b);
            ref var to = ref MemoryMarshal.GetReference(result);
            var one = new Vector<long>(x);
            var other = new Vector<long>(y);
            var seen = Vector<long>.Zero;
            for (; i <= result.Length - Vector<long>.Count; i += Vector<long>.Count)
            {
                var left = TA.One ? one : Vector.LoadUnsafe(ref x, (nuint)i);
                var right = TB.One ? other : Vector.LoadUnsafe(ref y, (nuint)i);
                var value = left - right;
                seen |= (left ^ right) & (left ^ value);
                value.StoreUnsafe(ref to, (nuint)i);
            }

            if (Vector.LessThanAny(seen, Vector<long>.Zero)) overflow = -1;
        }

        for (; i < result.Length; i++)
        {
            var (left, right) = (a[TA.One ? 0 : i], b[TB.One ? 0 : i]);
            var value = unchecked(left - right);
            overflow |= (left ^ right) & (left ^ value);
            result[i] = value;
        }

        return overflow >= 0;
    }

    /// <summary>False where a long is the smallest there is, whose size is not a long.</summary>
    public static bool Absolute(ReadOnlySpan<long> cells, Span<long> result)
    {
        var i = 0;
        var fits = true;
        if (Vector.IsHardwareAccelerated)
        {
            ref var x = ref MemoryMarshal.GetReference(cells);
            ref var to = ref MemoryMarshal.GetReference(result);
            var smallest = new Vector<long>(long.MinValue);
            var seen = Vector<long>.Zero;
            for (; i <= result.Length - Vector<long>.Count; i += Vector<long>.Count)
            {
                var value = Vector.LoadUnsafe(ref x, (nuint)i);
                seen |= Vector.Equals(value, smallest);
                Vector.ConditionalSelect(Vector.LessThan(value, Vector<long>.Zero), -value, value)
                    .StoreUnsafe(ref to, (nuint)i);
            }

            fits = seen == Vector<long>.Zero;
        }

        for (; i < result.Length; i++)
        {
            var value = cells[i];
            fits &= value != long.MinValue;
            result[i] = value < 0 ? unchecked(-value) : value;
        }

        return fits;
    }

    // Not Math.Abs, which takes the sign off -0.0 and NaN, where abs negates only what is less than 0.
    public static void Absolute(ReadOnlySpan<double> cells, Span<double> result)
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            ref var x = ref MemoryMarshal.GetReference(cells);
            ref var to = ref MemoryMarshal.GetReference(result);
            for (; i <= result.Length - Vector<double>.Count; i += Vector<double>.Count)
            {
                var value = Vector.LoadUnsafe(ref x, (nuint)i);
                Vector.ConditionalSelect(Vector.LessThan(value, Vector<double>.Zero), -value, value)
                    .StoreUnsafe(ref to, (nuint)i);
            }
        }

        for (; i < result.Length; i++) result[i] = cells[i] < 0 ? -cells[i] : cells[i];
    }

    /// <summary>
    /// Of each row, the held value unless the next is greater than it, or less where not <paramref name="largest"/>. The
    /// held values have a place for every row, and the next may be one value for all of them.
    /// </summary>
    public static void Choose(bool largest, ReadOnlySpan<long> held, ReadOnlySpan<long> next, Span<long> result)
    {
        var one = next.Length != result.Length;
        var i = 0;
        if (Vector.IsHardwareAccelerated && result.Length > 0)
        {
            ref var x = ref MemoryMarshal.GetReference(held);
            ref var y = ref MemoryMarshal.GetReference(next);
            ref var to = ref MemoryMarshal.GetReference(result);
            var same = new Vector<long>(y);
            for (; i <= result.Length - Vector<long>.Count; i += Vector<long>.Count)
            {
                var kept = Vector.LoadUnsafe(ref x, (nuint)i);
                var other = one ? same : Vector.LoadUnsafe(ref y, (nuint)i);
                var better = largest ? Vector.GreaterThan(other, kept) : Vector.LessThan(other, kept);
                Vector.ConditionalSelect(better, other, kept).StoreUnsafe(ref to, (nuint)i);
            }
        }

        for (; i < result.Length; i++)
        {
            var (kept, other) = (held[i], next[one ? 0 : i]);
            result[i] = (largest ? other > kept : other < kept) ? other : kept;
        }
    }

    public static void Choose(bool largest, ReadOnlySpan<double> held, ReadOnlySpan<double> next, Span<double> result)
    {
        var one = next.Length != result.Length;
        var i = 0;
        if (Vector.IsHardwareAccelerated && result.Length > 0)
        {
            ref var x = ref MemoryMarshal.GetReference(held);
            ref var y = ref MemoryMarshal.GetReference(next);
            ref var to = ref MemoryMarshal.GetReference(result);
            var same = new Vector<double>(y);
            for (; i <= result.Length - Vector<double>.Count; i += Vector<double>.Count)
            {
                var kept = Vector.LoadUnsafe(ref x, (nuint)i);
                var other = one ? same : Vector.LoadUnsafe(ref y, (nuint)i);
                var better = largest ? Vector.GreaterThan(other, kept) : Vector.LessThan(other, kept);
                Vector.ConditionalSelect(better, other, kept).StoreUnsafe(ref to, (nuint)i);
            }
        }

        for (; i < result.Length; i++)
        {
            var (kept, other) = (held[i], next[one ? 0 : i]);
            result[i] = (largest ? other > kept : other < kept) ? other : kept;
        }
    }

    public static void ToDoubles(ReadOnlySpan<long> from, Span<double> result)
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated && !OperatingSystem.IsBrowser())
        {
            ref var x = ref MemoryMarshal.GetReference(from);
            ref var to = ref MemoryMarshal.GetReference(result);
            for (; i <= result.Length - Vector<long>.Count; i += Vector<long>.Count)
                Vector.ConvertToDouble(Vector.LoadUnsafe(ref x, (nuint)i)).StoreUnsafe(ref to, (nuint)i);
        }

        for (; i < result.Length; i++) result[i] = from[i];
    }

    // ---- comparisons

    private interface IComparing<T> where T : unmanaged, IComparisonOperators<T, T, bool>
    {
        static abstract bool Apply(T a, T b);

        /// <summary>All bits of a place set where it is true there.</summary>
        static abstract Vector<long> Apply(Vector<T> a, Vector<T> b);
    }

    private readonly struct Equal<T> : IComparing<T> where T : unmanaged, IComparisonOperators<T, T, bool>
    {
        public static bool Apply(T a, T b) => a == b;
        public static Vector<long> Apply(Vector<T> a, Vector<T> b) => Vector.AsVectorInt64(Vector.Equals(a, b));
    }

    private readonly struct NotEqual<T> : IComparing<T> where T : unmanaged, IComparisonOperators<T, T, bool>
    {
        public static bool Apply(T a, T b) => a != b;
        public static Vector<long> Apply(Vector<T> a, Vector<T> b) => ~Vector.AsVectorInt64(Vector.Equals(a, b));
    }

    private readonly struct Less<T> : IComparing<T> where T : unmanaged, IComparisonOperators<T, T, bool>
    {
        public static bool Apply(T a, T b) => a < b;
        public static Vector<long> Apply(Vector<T> a, Vector<T> b) => Vector.AsVectorInt64(Vector.LessThan(a, b));
    }

    private readonly struct Greater<T> : IComparing<T> where T : unmanaged, IComparisonOperators<T, T, bool>
    {
        public static bool Apply(T a, T b) => a > b;
        public static Vector<long> Apply(Vector<T> a, Vector<T> b) => Vector.AsVectorInt64(Vector.GreaterThan(a, b));
    }

    private readonly struct AtMost<T> : IComparing<T> where T : unmanaged, IComparisonOperators<T, T, bool>
    {
        public static bool Apply(T a, T b) => a <= b;
        public static Vector<long> Apply(Vector<T> a, Vector<T> b) => Vector.AsVectorInt64(Vector.LessThanOrEqual(a, b));
    }

    private readonly struct AtLeast<T> : IComparing<T> where T : unmanaged, IComparisonOperators<T, T, bool>
    {
        public static bool Apply(T a, T b) => a >= b;

        public static Vector<long> Apply(Vector<T> a, Vector<T> b) =>
            Vector.AsVectorInt64(Vector.GreaterThanOrEqual(a, b));
    }

    /// <summary>For longs and doubles, whose values are 8 bytes. A NaN is unequal to everything.</summary>
    public static void Compare<T>(FrameComparison op, ReadOnlySpan<T> a, ReadOnlySpan<T> b, Span<bool> result)
        where T : unmanaged, IComparisonOperators<T, T, bool>
    {
        switch (op)
        {
            case FrameComparison.Equal: Sides<T, Equal<T>>(a, b, result); break;
            case FrameComparison.NotEqual: Sides<T, NotEqual<T>>(a, b, result); break;
            case FrameComparison.Less: Sides<T, Less<T>>(a, b, result); break;
            case FrameComparison.Greater: Sides<T, Greater<T>>(a, b, result); break;
            case FrameComparison.AtMost: Sides<T, AtMost<T>>(a, b, result); break;
            default: Sides<T, AtLeast<T>>(a, b, result); break;
        }
    }

    private static void Sides<T, TOp>(ReadOnlySpan<T> a, ReadOnlySpan<T> b, Span<bool> result)
        where T : unmanaged, IComparisonOperators<T, T, bool> where TOp : struct, IComparing<T>
    {
        if (a.Length != result.Length) Compare<T, TOp, Same, Each>(a, b, result);
        else if (b.Length != result.Length) Compare<T, TOp, Each, Same>(a, b, result);
        else Compare<T, TOp, Each, Each>(a, b, result);
    }

    // Eight vectors of answers, each 8 bytes wide, are narrowed to one vector of bytes, which are bools.
    private static void Compare<T, TOp, TA, TB>(ReadOnlySpan<T> a, ReadOnlySpan<T> b, Span<bool> result)
        where T : unmanaged, IComparisonOperators<T, T, bool> where TOp : struct, IComparing<T>
        where TA : struct, ISide where TB : struct, ISide
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated && !OperatingSystem.IsBrowser() && result.Length > 0)
        {
            ref var x = ref MemoryMarshal.GetReference(a);
            ref var y = ref MemoryMarshal.GetReference(b);
            ref var to = ref Unsafe.As<bool, sbyte>(ref MemoryMarshal.GetReference(result));
            var one = new Vector<T>(x);
            var other = new Vector<T>(y);
            var width = Vector<long>.Count;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static Vector<long> At(ref T x, ref T y, Vector<T> one, Vector<T> other, int at) => TOp.Apply(
                TA.One ? one : Vector.LoadUnsafe(ref x, (nuint)at), TB.One ? other : Vector.LoadUnsafe(ref y, (nuint)at));

            for (; i <= result.Length - 8 * width; i += 8 * width)
            {
                var low = Vector.Narrow(
                    Vector.Narrow(At(ref x, ref y, one, other, i), At(ref x, ref y, one, other, i + width)),
                    Vector.Narrow(At(ref x, ref y, one, other, i + 2 * width), At(ref x, ref y, one, other, i + 3 * width)));
                var high = Vector.Narrow(
                    Vector.Narrow(At(ref x, ref y, one, other, i + 4 * width), At(ref x, ref y, one, other, i + 5 * width)),
                    Vector.Narrow(At(ref x, ref y, one, other, i + 6 * width), At(ref x, ref y, one, other, i + 7 * width)));
                (Vector.Narrow(low, high) & Vector<sbyte>.One).StoreUnsafe(ref to, (nuint)i);
            }
        }

        for (; i < result.Length; i++) result[i] = TOp.Apply(a[TA.One ? 0 : i], b[TB.One ? 0 : i]);
    }

    // ---- true and false, which are bytes of 1 and 0

    private static Span<byte> Bytes(Span<bool> bools) => MemoryMarshal.AsBytes(bools);

    private static ReadOnlySpan<byte> Bytes(ReadOnlySpan<bool> bools) => MemoryMarshal.AsBytes(bools);

    private interface ILogic
    {
        static abstract byte Apply(byte a, byte b);
        static abstract Vector<byte> Apply(Vector<byte> a, Vector<byte> b);
    }

    private readonly struct And : ILogic
    {
        public static byte Apply(byte a, byte b) => (byte)(a & b);
        public static Vector<byte> Apply(Vector<byte> a, Vector<byte> b) => a & b;
    }

    private readonly struct Or : ILogic
    {
        public static byte Apply(byte a, byte b) => (byte)(a | b);
        public static Vector<byte> Apply(Vector<byte> a, Vector<byte> b) => a | b;
    }

    private readonly struct AndNot : ILogic
    {
        public static byte Apply(byte a, byte b) => (byte)(a & ~b);
        public static Vector<byte> Apply(Vector<byte> a, Vector<byte> b) => Vector.AndNot(a, b);
    }

    private static void Combine<TOp>(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, Span<byte> result)
        where TOp : struct, ILogic
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            ref var x = ref MemoryMarshal.GetReference(a);
            ref var y = ref MemoryMarshal.GetReference(b);
            ref var to = ref MemoryMarshal.GetReference(result);
            for (; i <= result.Length - Vector<byte>.Count; i += Vector<byte>.Count)
                TOp.Apply(Vector.LoadUnsafe(ref x, (nuint)i), Vector.LoadUnsafe(ref y, (nuint)i))
                    .StoreUnsafe(ref to, (nuint)i);
        }

        for (; i < result.Length; i++) result[i] = TOp.Apply(a[i], b[i]);
    }

    public static void Both(ReadOnlySpan<bool> a, ReadOnlySpan<bool> b, Span<bool> result) =>
        Combine<And>(Bytes(a), Bytes(b), Bytes(result));

    public static void Either(ReadOnlySpan<bool> a, ReadOnlySpan<bool> b, Span<bool> result) =>
        Combine<Or>(Bytes(a), Bytes(b), Bytes(result));

    /// <summary>Makes false what is marked.</summary>
    public static void Clear(Span<bool> cells, ReadOnlySpan<bool> marked) =>
        Combine<AndNot>(Bytes(cells), Bytes(marked), Bytes(cells));

    public static void Not(ReadOnlySpan<bool> from, Span<bool> result)
    {
        var a = Bytes(from);
        var to = Bytes(result);
        var i = 0;
        if (Vector.IsHardwareAccelerated)
            for (; i <= to.Length - Vector<byte>.Count; i += Vector<byte>.Count)
                (new Vector<byte>(a[i..]) ^ Vector<byte>.One).CopyTo(to[i..]);
        for (; i < to.Length; i++) to[i] = (byte)(a[i] ^ 1);
    }

    /// <summary>
    /// The places where a span is <paramref name="wanted"/>, in order. How many there are is counted first, and then no
    /// branch is taken on a value, which a processor cannot guess where they are mixed.
    /// </summary>
    public static int[] Places(ReadOnlySpan<bool> cells, bool wanted)
    {
        var bytes = Bytes(cells);
        var count = cells.Count(wanted);
        var places = new int[count];
        var flip = wanted ? 0 : 1;
        // It stops at the last place that is wanted, so it never writes past the end.
        for (int i = 0, found = 0; found < count; i++)
        {
            places[found] = i;
            found += bytes[i] ^ flip;
        }

        return places;
    }

    // ---- summaries of values of which none is missing

    /// <summary>
    /// The exact sum. The two halves of each value are added apart, and neither half of a sum of fewer than 2^31 values
    /// can overflow.
    /// </summary>
    public static Int128 Sum(ReadOnlySpan<long> cells)
    {
        var i = 0;
        Int128 sum = 0;
        if (Vector.IsHardwareAccelerated)
        {
            ref var x = ref MemoryMarshal.GetReference(cells);
            var low = Vector<long>.Zero;
            var high = Vector<long>.Zero;
            var half = new Vector<long>(uint.MaxValue);
            for (; i <= cells.Length - Vector<long>.Count; i += Vector<long>.Count)
            {
                var value = Vector.LoadUnsafe(ref x, (nuint)i);
                low += value & half;
                high += Vector.ShiftRightArithmetic(value, 32);
            }

            for (var lane = 0; lane < Vector<long>.Count; lane++) sum += ((Int128)high[lane] << 32) + low[lane];
        }

        for (; i < cells.Length; i++) sum += cells[i];
        return sum;
    }

    /// <summary>
    /// The largest or the smallest of at least one double, as keeping one value at a time does it: NaN beats every
    /// number, the last one found being kept, and of two zeros, which are equal, the first is kept.
    /// </summary>
    public static double Extreme(ReadOnlySpan<double> cells, bool largest)
    {
        var none = largest ? double.NegativeInfinity : double.PositiveInfinity;
        var best = none;
        var notANumber = false;
        var i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            ref var x = ref MemoryMarshal.GetReference(cells);
            var held = new Vector<double>(none);
            var numbers = Vector<long>.AllBitsSet;
            for (; i <= cells.Length - Vector<double>.Count; i += Vector<double>.Count)
            {
                var value = Vector.LoadUnsafe(ref x, (nuint)i);
                held = largest ? Vector.Max(held, value) : Vector.Min(held, value);
                numbers &= Vector.Equals(value, value);
            }

            notANumber = numbers != Vector<long>.AllBitsSet;
            for (var lane = 0; lane < Vector<double>.Count; lane++)
                best = largest ? Math.Max(best, held[lane]) : Math.Min(best, held[lane]);
        }

        for (; i < cells.Length; i++)
        {
            notANumber |= double.IsNaN(cells[i]);
            best = largest ? Math.Max(best, cells[i]) : Math.Min(best, cells[i]);
        }

        if (notANumber)
            for (var at = cells.Length - 1;; at--)
                if (double.IsNaN(cells[at]))
                    return cells[at];

        if (best != 0) return best;
        for (var at = 0;; at++)
            if (cells[at] == 0)
                return cells[at];
    }
}
