using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Lispish;

/// <summary>
/// Frames to and from Apache.Arrow record batches. The package is not referenced, so its types are found by name; only a
/// few calls a column are made that way, and the cells are moved in and out of the buffers of the Arrow columnar format.
/// </summary>
internal sealed class ArrowFrames(Assembly arrow)
{
    private static readonly BigInteger Limit = BigInteger.Pow(10, 38);

    public Type Type(string name) => arrow.GetType("Apache.Arrow." + name, throwOnError: true)!;

    // Calls the constructor that takes these, leaving the parameters after them as they default.
    public object New(string type, params object?[] given)
    {
        var constructor = Type(type).GetConstructors().First(c =>
        {
            var parameters = c.GetParameters();
            return parameters.Length >= given.Length
                   && parameters.Skip(given.Length).All(p => p.HasDefaultValue)
                   && parameters.Take(given.Length).Select((p, i) => given[i] is null
                       ? !p.ParameterType.IsValueType
                       : p.ParameterType.IsInstanceOfType(given[i])).All(ok => ok);
        });
        var all = constructor.GetParameters()
            .Select((p, i) => i < given.Length ? given[i] : p.DefaultValue).ToArray();
        return constructor.Invoke(all);
    }

    private static object? Get(object target, string name)
    {
        var type = target.GetType();
        return type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) is { } property
            ? property.GetValue(target)
            : type.GetField(name)!.GetValue(target);
    }

    private Array Items(string type, IReadOnlyList<object> items)
    {
        var array = Array.CreateInstance(Type(type), items.Count);
        for (var i = 0; i < items.Count; i++) array.SetValue(items[i], i);
        return array;
    }

    // ---- writing

    private object DataType(ArrowKind kind) => kind.Type switch
    {
        ArrowType.Int => New("Types.Int64Type"),
        ArrowType.Huge => New("Types.Decimal128Type", 38, 0),
        ArrowType.Double => New("Types.DoubleType"),
        ArrowType.Decimal => New("Types.Decimal128Type", 38, kind.Scale),
        ArrowType.String => New("Types.StringType"),
        ArrowType.Bool => New("Types.BooleanType"),
        ArrowType.Day => New("Types.Date32Type"),
        _ => New("Types.TimestampType", Enum.Parse(Type("Types.TimeUnit"), "Microsecond"), null)
    };

    public object Schema(IReadOnlyList<string> names, IReadOnlyList<ArrowKind> kinds) => New("Schema",
        Items("Field", [.. names.Select((n, i) => New("Field", n, DataType(kinds[i]), true))]), null);

    /// <summary>A record batch of a frame whose columns are of the kinds, or can be made into them.</summary>
    public object Batch(object schema, FrameValue frame, IReadOnlyList<ArrowKind> kinds)
    {
        var buildArray = Type("ArrowArrayFactory").GetMethod("BuildArray")!;
        var arrays = frame.Columns.Select((column, i) => buildArray.Invoke(null, [Data(column, kinds[i])])!).ToList();
        return New("RecordBatch", schema, Items("IArrowArray", arrays), frame.Height);
    }

    private object Data(FrameColumn column, ArrowKind kind)
    {
        var length = column.Length;
        var validity = new byte[(length + 7) / 8];
        var missing = 0;
        for (var row = 0; row < length; row++)
            if (column.IsMissing(row)) missing++;
            else validity[row / 8] |= (byte)(1 << (row % 8));

        var values = new System.Collections.Generic.List<byte[]> { missing == 0 ? [] : validity };
        values.AddRange(Cells(column, kind));
        var buffers = Items("ArrowBuffer", [.. values.Select(b => New("ArrowBuffer", new ReadOnlyMemory<byte>(b)))]);
        return New("ArrayData", DataType(kind), length, missing, 0, buffers, null);
    }

    // The buffers after the one that marks the missing cells, whose places are left as zero.
    private static IEnumerable<byte[]> Cells(FrameColumn column, ArrowKind kind)
    {
        var length = column.Length;
        switch (kind.Type)
        {
            case ArrowType.String:
                var offsets = new int[length + 1];
                var text = new MemoryStream();
                var strings = Typed<string>(column);
                for (var row = 0; row < length; row++)
                {
                    if (!column.IsMissing(row)) text.Write(Encoding.UTF8.GetBytes(strings!.Cells[row]));
                    offsets[row + 1] = checked((int)text.Length);
                }

                return [Bytes<int>(offsets), text.ToArray()];
            case ArrowType.Bool:
                var bits = new byte[(length + 7) / 8];
                var flags = Typed<bool>(column);
                for (var row = 0; row < length; row++)
                    if (!column.IsMissing(row) && flags!.Cells[row]) bits[row / 8] |= (byte)(1 << (row % 8));
                return [bits];
            case ArrowType.Int:
                var longs = new long[length];
                var ints = column as FrameColumn.TypedColumn<long>;
                for (var row = 0; row < length; row++)
                    if (!column.IsMissing(row)) longs[row] = ints is null ? ((IntValue)column[row]).Value : ints.Cells[row];
                return [Bytes<long>(longs)];
            case ArrowType.Double:
                var reals = new double[length];
                for (var row = 0; row < length; row++)
                    if (!column.IsMissing(row))
                        reals[row] = column switch
                        {
                            FrameColumn.TypedColumn<double> d => d.Cells[row],
                            FrameColumn.TypedColumn<long> n => n.Cells[row],
                            _ => column[row] switch
                            {
                                IntValue number => number.Value,
                                BigIntValue big => (double)big.Value,
                                var other => ((DoubleValue)other).Value
                            }
                        };
                return [Bytes<double>(reals)];
            case ArrowType.Day:
                var days = new int[length];
                var dates = Typed<DateTime>(column);
                for (var row = 0; row < length; row++)
                    if (!column.IsMissing(row))
                        days[row] = DateOnly.FromDateTime(dates!.Cells[row]).DayNumber - Epoch.DayNumber;
                return [Bytes<int>(days)];
            case ArrowType.Time:
                var micros = new long[length];
                var times = Typed<DateTime>(column);
                for (var row = 0; row < length; row++)
                    if (!column.IsMissing(row))
                        micros[row] = (times!.Cells[row].Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMicrosecond;
                return [Bytes<long>(micros)];
            default:
                var wide = new byte[length * 16];
                var scale = BigInteger.Pow(10, kind.Scale);
                for (var row = 0; row < length; row++)
                    if (!column.IsMissing(row))
                        BinaryPrimitives.WriteInt128LittleEndian(wide.AsSpan(row * 16),
                            (Int128)Unscaled(column, row, kind.Scale, scale));
                return [wide];
        }
    }

    // The column as one of cells of a type, or null where it has no cells to write. A column that is of something else
    // was refused before it got here (see CanWrite), so that the cast fails rather than a value being lost.
    private static FrameColumn.TypedColumn<T>? Typed<T>(FrameColumn column) =>
        column.Present() == 0 ? null : (FrameColumn.TypedColumn<T>)column;

    /// <summary>Whether every value of a column can be written as a kind.</summary>
    public static bool CanWrite(FrameColumn column, ArrowKind kind)
    {
        var number = kind.Type is ArrowType.Int or ArrowType.Huge or ArrowType.Double or ArrowType.Decimal;
        if (column.Type == FrameType.Any)
        {
            for (var row = 0; row < column.Length; row++)
                if (!(column[row] switch
                    {
                        NilValue => true,
                        IntValue => number,
                        BigIntValue => number && kind.Type != ArrowType.Int,
                        _ => false
                    }))
                    return false;
            return true;
        }

        return column.Present() == 0 || column.Type switch
        {
            FrameType.Int => number,
            FrameType.Double => kind.Type == ArrowType.Double,
            FrameType.Decimal => kind.Type == ArrowType.Decimal,
            FrameType.String => kind.Type == ArrowType.String,
            FrameType.Bool => kind.Type == ArrowType.Bool,
            _ => kind.Type == ArrowType.Time
                 || kind.Type == ArrowType.Day && column is FrameColumn.TypedColumn<DateTime> { Days: true }
        };
    }

    private static readonly DateOnly Epoch = new(1970, 1, 1);

    private static byte[] Bytes<T>(ReadOnlySpan<T> cells) where T : unmanaged => MemoryMarshal.AsBytes(cells).ToArray();

    // The cell as a whole number of the column's smallest places, which the survey of the column has checked will fit.
    private static BigInteger Unscaled(FrameColumn column, int row, int scale, BigInteger power) => column switch
    {
        FrameColumn.TypedColumn<decimal> d => Unscaled(d.Cells[row], scale),
        FrameColumn.TypedColumn<long> n => n.Cells[row] * power,
        _ => column[row] switch
        {
            BigIntValue big => big.Value * power,
            IntValue number => number.Value * power,
            var other => Unscaled(((DecimalValue)other).Value, scale)
        }
    };

    private static BigInteger Unscaled(decimal value, int scale)
    {
        Span<int> parts = stackalloc int[4];
        decimal.GetBits(value, parts);
        var digits = new BigInteger((uint)parts[0]) | new BigInteger((uint)parts[1]) << 32
            | new BigInteger((uint)parts[2]) << 64;
        digits *= BigInteger.Pow(10, scale - value.Scale);
        return value < 0 ? -digits : digits;
    }

    /// <summary>Whether a number fits the 38 digits of a decimal of a scale.</summary>
    public static bool Fits(BigInteger number, int scale) => BigInteger.Abs(number) * BigInteger.Pow(10, scale) < Limit;

    public static bool Fits(decimal number, int scale) => BigInteger.Abs(Unscaled(number, scale)) < Limit;

    // ---- reading

    /// <summary>The names and types of a schema, as a frame of no rows.</summary>
    public FrameValue Empty(object schema, Func<string, string, EvalException> unsupported)
    {
        var columns = ImmutableArray.CreateBuilder<FrameColumn>();
        foreach (var field in (System.Collections.IEnumerable)Get(schema, "FieldsList")!)
        {
            var name = (string)Get(field, "Name")!;
            var type = Get(field, "DataType")!;
            columns.Add(TypeName(type) switch
            {
                "Int8" or "Int16" or "Int32" or "Int64" or "UInt8" or "UInt16" or "UInt32" or "UInt64" =>
                    FrameColumn.Ints(name, [], null),
                "Float" or "Double" => FrameColumn.Doubles(name, [], null),
                "Decimal128" => IsHuge(type) ? FrameColumn.Ints(name, [], null) : FrameColumn.Decimals(name, [], null),
                "String" or "LargeString" or "StringView" => FrameColumn.Strings(name, [], null),
                "Dictionary" when IsText(Get(type, "ValueType")!) => FrameColumn.Strings(name, [], null),
                "Boolean" => FrameColumn.Bools(name, [], null),
                "Date32" or "Date64" => FrameColumn.Dates(name, [], null, true),
                "Timestamp" => FrameColumn.Dates(name, [], null, false),
                "Null" => FrameColumn.Any(name, []),
                var other => throw unsupported(name, other)
            });
        }

        return new FrameValue(columns.ToImmutable(), 0);
    }

    private static string TypeName(object type) => Get(type, "TypeId")!.ToString()!;

    private static bool IsText(object type) => TypeName(type) is "String" or "LargeString" or "StringView";

    // A sum of whole numbers, which DuckDB holds in 128 bits, is a decimal of no places to Arrow.
    private static bool IsHuge(object type) => (int)Get(type, "Precision")! == 38 && (int)Get(type, "Scale")! == 0;

    public FrameValue Frame(object batch, FrameValue schema, Func<string, string, EvalException> unsupported)
    {
        var length = (int)Get(batch, "Length")!;
        var columns = ImmutableArray.CreateBuilder<FrameColumn>(schema.Width);
        var i = 0;
        foreach (var array in (System.Collections.IEnumerable)Get(batch, "Arrays")!)
        {
            var data = Type("IArrowArray").GetProperty("Data")?.GetValue(array) ?? Get(array, "Data")!;
            var name = schema.Columns[i++].Name;
            columns.Add(Read(name, data, length, unsupported));
        }

        return new FrameValue(columns.ToImmutable(), length);
    }

    private static ReadOnlySpan<byte> Buffer(object data, int index)
    {
        var buffers = (Array)Get(data, "Buffers")!;
        return index < buffers.Length
            ? ((ReadOnlyMemory<byte>)Get(buffers.GetValue(index)!, "Memory")!).Span
            : default;
    }

    private static bool Bit(ReadOnlySpan<byte> bits, int at) => (bits[at / 8] & 1 << (at % 8)) != 0;

    private static bool[]? Missing(object data, int offset, int length)
    {
        var validity = Buffer(data, 0);
        if (validity.IsEmpty) return null;
        bool[]? missing = null;
        for (var row = 0; row < length; row++)
            if (!Bit(validity, offset + row)) (missing ??= new bool[length])[row] = true;
        return missing;
    }

    private static T[] Numbers<TFrom, T>(object data, int offset, int length, Func<TFrom, T> convert)
        where TFrom : unmanaged
    {
        var from = MemoryMarshal.Cast<byte, TFrom>(Buffer(data, 1));
        var cells = new T[length];
        for (var row = 0; row < length; row++) cells[row] = convert(from[offset + row]);
        return cells;
    }

    private FrameColumn Read(string name, object data, int length, Func<string, string, EvalException> unsupported)
    {
        var type = Get(data, "DataType")!;
        var offset = (int)Get(data, "Offset")!;
        var kind = TypeName(type);
        if (kind == "Null")
        {
            var nils = new SExprBase[length];
            System.Array.Fill(nils, NilValue.Instance);
            return FrameColumn.Any(name, nils);
        }

        var missing = Missing(data, offset, length);
        switch (kind)
        {
            case "Int8": return FrameColumn.Ints(name, Numbers<sbyte, long>(data, offset, length, v => v), missing);
            case "Int16": return FrameColumn.Ints(name, Numbers<short, long>(data, offset, length, v => v), missing);
            case "Int32": return FrameColumn.Ints(name, Numbers<int, long>(data, offset, length, v => v), missing);
            case "Int64": return FrameColumn.Ints(name, Numbers<long, long>(data, offset, length, v => v), missing);
            case "UInt8": return FrameColumn.Ints(name, Numbers<byte, long>(data, offset, length, v => v), missing);
            case "UInt16": return FrameColumn.Ints(name, Numbers<ushort, long>(data, offset, length, v => v), missing);
            case "UInt32": return FrameColumn.Ints(name, Numbers<uint, long>(data, offset, length, v => v), missing);
            case "UInt64":
                return Whole(name, Numbers<ulong, BigInteger>(data, offset, length, v => v), missing);
            case "Float": return FrameColumn.Doubles(name, Numbers<float, double>(data, offset, length, v => v), missing);
            case "Double": return FrameColumn.Doubles(name, Numbers<double, double>(data, offset, length, v => v), missing);
            case "Boolean":
                var bits = Buffer(data, 1);
                var flags = new bool[length];
                for (var row = 0; row < length; row++) flags[row] = Bit(bits, offset + row);
                return FrameColumn.Bools(name, flags, missing);
            case "Date32":
                return FrameColumn.Dates(name,
                    Numbers<int, DateTime>(data, offset, length, v => DateTime.UnixEpoch.AddDays(v)), missing, true);
            case "Date64":
                return FrameColumn.Dates(name,
                    Numbers<long, DateTime>(data, offset, length, v => DateTime.UnixEpoch.AddMilliseconds(v)), missing, true);
            case "Timestamp":
                var perTick = Get(type, "Unit")!.ToString() switch
                {
                    "Second" => TimeSpan.TicksPerSecond,
                    "Millisecond" => TimeSpan.TicksPerMillisecond,
                    "Microsecond" => TimeSpan.TicksPerMicrosecond,
                    _ => 0L // nanoseconds, of which there are 100 to a tick
                };
                return FrameColumn.Dates(name, Numbers<long, DateTime>(data, offset, length,
                    v => DateTime.UnixEpoch.AddTicks(perTick == 0 ? v / 100 : v * perTick)), missing, false);
            case "Decimal128":
                var scale = (int)Get(type, "Scale")!;
                var raw = Numbers<Int128, Int128>(data, offset, length, v => v);
                if (IsHuge(type))
                    return Whole(name, [.. raw.Select((v, row) => missing?[row] == true ? 0 : (BigInteger)v)], missing);
                var decimals = new decimal[length];
                for (var row = 0; row < length; row++)
                    if (missing?[row] != true) decimals[row] = Decimal(name, raw[row], scale, unsupported);
                return FrameColumn.Decimals(name, decimals, missing);
            case "String":
            case "LargeString":
            case "StringView":
                return FrameColumn.Strings(name, Strings(data, kind, offset, length, missing), missing);
            // Arrow's indexes are whole numbers of 8 to 64 bits. Any others are refused below.
            case "Dictionary" when IsText(Get(type, "ValueType")!) && IsIndex(TypeName(Get(type, "IndexType")!)):
                var values = Get(data, "Dictionary")!;
                var held = (FrameColumn.TypedColumn<string>)Read(name, values, (int)Get(values, "Length")!, unsupported);
                var width = TypeName(Get(type, "IndexType")!);
                var indexes = width switch
                {
                    "Int8" or "UInt8" => Numbers<byte, int>(data, offset, length, v => v),
                    "Int16" or "UInt16" => Numbers<ushort, int>(data, offset, length, v => v),
                    "Int32" => Numbers<int, int>(data, offset, length, v => v),
                    // A missing cell may hold anything, so is not converted with a check.
                    "UInt32" => Numbers<uint, int>(data, offset, length, v => unchecked((int)v)),
                    "Int64" => Numbers<long, int>(data, offset, length, v => unchecked((int)v)),
                    _ => Numbers<ulong, int>(data, offset, length, v => unchecked((int)v))
                };
                var cells = new string[length];
                for (var row = 0; row < length; row++)
                    if (missing?[row] != true) cells[row] = held.Cells[indexes[row]];
                return FrameColumn.Strings(name, cells, missing);
            default:
                throw unsupported(name, kind);
        }
    }

    private static bool IsIndex(string type) =>
        type is "Int8" or "UInt8" or "Int16" or "UInt16" or "Int32" or "UInt32" or "Int64" or "UInt64";

    private static string[] Strings(object data, string kind, int offset, int length, bool[]? missing)
    {
        var cells = new string[length];
        for (var row = 0; row < length; row++)
        {
            if (missing?[row] == true) continue;
            var at = offset + row;
            if (kind == "StringView")
            {
                var view = Buffer(data, 1).Slice(at * 16, 16);
                var size = BinaryPrimitives.ReadInt32LittleEndian(view);
                cells[row] = size <= 12
                    ? Encoding.UTF8.GetString(view.Slice(4, size))
                    : Encoding.UTF8.GetString(Buffer(data, 2 + BinaryPrimitives.ReadInt32LittleEndian(view[8..]))
                        .Slice(BinaryPrimitives.ReadInt32LittleEndian(view[12..]), size));
                continue;
            }

            long start, end;
            if (kind == "String")
            {
                var offsets = MemoryMarshal.Cast<byte, int>(Buffer(data, 1));
                (start, end) = (offsets[at], offsets[at + 1]);
            }
            else
            {
                var offsets = MemoryMarshal.Cast<byte, long>(Buffer(data, 1));
                (start, end) = (offsets[at], offsets[at + 1]);
            }

            cells[row] = Encoding.UTF8.GetString(Buffer(data, 2)[checked((int)start)..checked((int)end)]);
        }

        return cells;
    }

    private static decimal Decimal(string name, Int128 raw, int scale, Func<string, string, EvalException> unsupported)
    {
        var size = raw < 0 ? -raw : raw;
        if (scale is < 0 or > 28 || size >> 96 != 0) throw unsupported(name, "Decimal128 with more digits than .NET holds");
        return new decimal((int)(uint)size, (int)(uint)(size >> 32), (int)(uint)(size >> 64), raw < 0, (byte)scale);
    }

    /// <summary>A column of whole numbers, which is of ints unless one is too big for that.</summary>
    public static FrameColumn Whole(string name, BigInteger[] cells, bool[]? missing)
    {
        if (cells.All(v => v >= long.MinValue && v <= long.MaxValue))
            return FrameColumn.Ints(name, [.. cells.Select(v => (long)v)], missing);
        return FrameColumn.Any(name,
            [.. cells.Select((v, row) => missing?[row] == true ? (SExprBase)NilValue.Instance : Lispish.Numbers.Integer(v))]);
    }
}
