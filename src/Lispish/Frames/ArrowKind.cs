namespace Lispish;

/// <summary>
/// What a column of a frame is written to Arrow as, and the SQL type it has in DuckDB. It is one for the whole column,
/// whatever batches it comes in. <see cref="Scale"/> is the digits after the point of a decimal.
/// </summary>
internal readonly record struct ArrowKind(ArrowType Type, int Scale = 0)
{
    public string Sql => Type switch
    {
        ArrowType.Int => "BIGINT",
        ArrowType.Huge => "HUGEINT",
        ArrowType.Double => "DOUBLE",
        ArrowType.Decimal => $"DECIMAL(38,{Scale})",
        ArrowType.String => "VARCHAR",
        ArrowType.Bool => "BOOLEAN",
        ArrowType.Day => "DATE",
        _ => "TIMESTAMP"
    };
}

internal enum ArrowType { Int, Huge, Double, Decimal, String, Bool, Day, Time }
