namespace Lispish;

// The columns that a type of a frame says it has, as in (Frame {:units Int64}), (Frame (open {...})) or (Frame Sale).
internal static class FrameSchema
{
    public static bool IsFrame(string name) => name is "Frame" or "Plan" or "GroupedFrame";

    // The columns of what a frame type is applied to, or null if it says none.
    public static ShapeType? Columns(TypeExpr applied) => applied switch
    {
        ShapeType shape => shape,
        RecordStaticType record => new ShapeType([.. record.Fields.Select(f => new ShapeEntry(f.Name, f.Type))]),
        DeclaredType { Record: { } made } => new ShapeType([.. made.Fields.Select((field, i) =>
            new ShapeEntry(field, i < made.Types.Length && made.Types[i] is { } declared ? declared.Type : TypeExpr.Any))]),
        _ => null
    };

    public static ShapeType? Of(TypeExpr? type) =>
        type is null ? null
        : Mismatch.Held(type) is NamedType { Arguments: [var applied, ..], Name: var name } && IsFrame(name) ? Columns(applied)
        : null;

    /// <summary>The type of the cells of a column that is not missing any.</summary>
    public static TypeExpr Cells(FrameType type) => new NamedType(type switch
    {
        FrameType.Int => "Int64",
        FrameType.Double => "Double",
        FrameType.Decimal => "Decimal",
        FrameType.String => "String",
        FrameType.Bool => "Boolean",
        FrameType.Date => "DateTime",
        _ => "Any"
    });

    public static ShapeType Of(FrameValue frame) => new([.. frame.Columns.Select(c =>
    {
        var cells = Cells(c.Type);
        var missing = !cells.Equals(TypeExpr.Any) && c.Present() < c.Length;
        return new ShapeEntry(c.Name, missing ? new UnionType(cells, TypeExpr.Nil) : cells);
    })]);

    // Whether no frame of the one columns can have the other, as where one that is certainly there is not.
    public static bool Never(ShapeType held, ShapeType asked) =>
        asked.Entries.Any(wanted => held.Entries.FirstOrDefault(h => h.Key == wanted.Key) is { } has
            ? Unify.Never(has.Type, wanted.Type)
            : !held.Open && !wanted.Optional)
        || !asked.Open && held.Entries.Any(has => !has.Optional && asked.Entries.All(e => e.Key != has.Key));

    // The first thing about a frame that its columns refuse, or null.
    public static Mismatch? Find(FrameValue frame, ShapeType columns, TypeExpr type, Func<SExprBase, SExprBase, bool>? passes)
    {
        foreach (var entry in columns.Entries)
        {
            var key = new KeywordValue(entry.Key);
            if (frame.Column(entry.Key) is not { } column)
            {
                if (entry.Optional) continue;
                return new(Trouble.MissingColumn, [], frame, type) { Key = key };
            }

            var nil = TypeRules.Accepts(NilValue.Instance, entry.Type, passes);
            var all = column.Type != FrameType.Any && TypeRules.Between(Cells(column.Type), WithoutNil(entry.Type)) == Fit.Always;
            if (all && (nil || column.Present() == column.Length)) continue;
            for (var row = 0; row < column.Length; row++)
                if (column[row] is NilValue)
                {
                    if (!nil) return new(Trouble.MissingCell, [new(row)], frame, entry.Type) { Key = key };
                }
                else if (!all && !TypeRules.Accepts(column[row], entry.Type, passes))
                {
                    return new(Trouble.ColumnType, [new(row)], new KeywordValue(column.Type.Name()), entry.Type) { Key = key };
                }
        }

        return !columns.Open && frame.Columns.FirstOrDefault(c => columns.Entries.All(e => e.Key != c.Name)) is { } extra
            ? new(Trouble.ExtraColumn, [], frame, type) { Key = new KeywordValue(extra.Name) }
            : null;

        static TypeExpr WithoutNil(TypeExpr type) => TypeSubstitution.WithoutNil(type);
    }
}
