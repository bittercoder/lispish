namespace Lispish;

/// <summary>What the cells of a column are. A cell of any type can also be missing, which reads as nil.</summary>
internal enum FrameType
{
    Int,
    Double,
    Decimal,
    String,
    Bool,
    Date,
    Any
}

/// <summary>
/// A named column of a frame, which never changes. Its cells are held in an array of their own type, with a mask of the
/// missing ones, so that a slice or a column picked into another frame shares them.
/// </summary>
internal abstract class FrameColumn(string name, FrameType type)
{
    public string Name { get; } = name;
    public FrameType Type { get; } = type;

    public abstract int Length { get; }

    /// <summary>The value of a cell, which is nil where it is missing.</summary>
    public abstract SExprBase this[int row] { get; }

    /// <summary>Some of the cells, which shares them with this column.</summary>
    public abstract FrameColumn Slice(int start, int count);

    /// <summary>Whether nothing that a cell holds can be changed. Only a column of any type can hold such a thing.</summary>
    public virtual bool IsImmutable => true;

    /// <summary>Makes a column of the values, typed by what they are.</summary>
    public static FrameColumn Of(string name, IReadOnlyList<SExprBase> values) => TypeOf(values) switch
    {
        FrameType.Int => Typed(name, FrameType.Int, values, v => v is IntValue i ? i.Value : ((ByteValue)v).Value, Numbers.Int),
        FrameType.Double => Typed(name, FrameType.Double, values, ToDouble, v => new DoubleValue(v)),
        FrameType.Decimal => Typed(name, FrameType.Decimal, values, ToDecimal, v => new DecimalValue(v)),
        FrameType.String => Typed(name, FrameType.String, values, v => ((StringValue)v).Value, v => new StringValue(v)),
        FrameType.Bool => Typed(name, FrameType.Bool, values, v => ((BooleanValue)v).Value,
            v => v ? BooleanValue.True : BooleanValue.False),
        FrameType.Date => Dates(name, values),
        _ => new AnyColumn(name, values.ToArray())
    };

    // The one type that every value that is not nil fits. An int fits a double or a decimal column; nothing else mixes.
    private static FrameType TypeOf(IReadOnlyList<SExprBase> values)
    {
        FrameType? found = null;
        foreach (var value in values)
        {
            FrameType next;
            switch (value)
            {
                case NilValue: continue;
                case IntValue or ByteValue: next = FrameType.Int; break;
                case DoubleValue or FloatValue: next = FrameType.Double; break;
                case DecimalValue: next = FrameType.Decimal; break;
                case StringValue: next = FrameType.String; break;
                case BooleanValue: next = FrameType.Bool; break;
                case DotNetObject { Value: DateTime or DateOnly }: next = FrameType.Date; break;
                default: return FrameType.Any;
            }

            if (found is null || found == next) found = next;
            else if (found == FrameType.Int && next is FrameType.Double or FrameType.Decimal) found = next;
            else if (next != FrameType.Int || found is not (FrameType.Double or FrameType.Decimal)) return FrameType.Any;
        }

        return found ?? FrameType.Any;
    }

    private static double ToDouble(SExprBase value) => value switch
    {
        DoubleValue d => d.Value,
        FloatValue f => f.Value,
        IntValue i => i.Value,
        _ => ((ByteValue)value).Value
    };

    private static decimal ToDecimal(SExprBase value) => value switch
    {
        DecimalValue d => d.Value,
        IntValue i => i.Value,
        _ => ((ByteValue)value).Value
    };

    // A column of DateOnly gives DateOnly back. One with any DateTime is of DateTime.
    private static FrameColumn Dates(string name, IReadOnlyList<SExprBase> values)
    {
        var days = values.All(v => v is NilValue or DotNetObject { Value: DateOnly });
        return Typed(name, FrameType.Date, values,
            v => ((DotNetObject)v).Value is DateOnly day ? day.ToDateTime(default) : (DateTime)((DotNetObject)v).Value,
            days ? v => new DotNetObject(DateOnly.FromDateTime(v)) : v => new DotNetObject(v));
    }

    private static FrameColumn Typed<T>(string name, FrameType type, IReadOnlyList<SExprBase> values,
        Func<SExprBase, T> read, Func<T, SExprBase> box)
    {
        var cells = new T[values.Count];
        bool[]? missing = null;
        for (var i = 0; i < cells.Length; i++)
            if (values[i] is NilValue) (missing ??= new bool[cells.Length])[i] = true;
            else cells[i] = read(values[i]);
        return new TypedColumn<T>(name, type, cells, missing, box);
    }

    private sealed class TypedColumn<T>(string name, FrameType type, ReadOnlyMemory<T> cells, ReadOnlyMemory<bool> missing,
        Func<T, SExprBase> box) : FrameColumn(name, type)
    {
        public override int Length => cells.Length;

        public override SExprBase this[int row] =>
            !missing.IsEmpty && missing.Span[row] ? NilValue.Instance : box(cells.Span[row]);

        public override FrameColumn Slice(int start, int count) => new TypedColumn<T>(Name, Type,
            cells.Slice(start, count), missing.IsEmpty ? missing : missing.Slice(start, count), box);
    }

    private sealed class AnyColumn(string name, ReadOnlyMemory<SExprBase> cells) : FrameColumn(name, FrameType.Any)
    {
        private bool? _immutable;

        public override int Length => cells.Length;
        public override SExprBase this[int row] => cells.Span[row];
        public override FrameColumn Slice(int start, int count) => new AnyColumn(Name, cells.Slice(start, count));

        public override bool IsImmutable => _immutable ??= AllImmutable();

        private bool AllImmutable()
        {
            foreach (var cell in cells.Span)
                if (!Evaluator.IsImmutable(cell)) return false;
            return true;
        }
    }
}
