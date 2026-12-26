using System.Collections.Immutable;

namespace Lispish;

/// <summary>
/// An expression over the columns of a frame, as data: what f/where, f/with and f/sort-by are given once their macros
/// have read it. It is worked out a column at a time (see Evaluator.FrameExpressions.cs), and can be asked which columns
/// it reads before it is.
/// </summary>
internal abstract record FrameExpression : AtomBase
{
    internal sealed override string KindName => "value";

    /// <summary>The expressions this one is made of.</summary>
    public virtual IEnumerable<FrameExpression> Parts => [];

    public override string ToSyntax() => "#<expression>";
}

/// <summary>A column, which was written as a keyword or with col.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record ColumnExpression(string Name, SExprBase Written) : FrameExpression
{
    public override string ToSyntax() => ":" + Name;
}

/// <summary>
/// A part of the expression that reads no column, so is ordinary code of the program's. It is worked out once, and only
/// if it is needed: <see cref="Source"/> is its value, or where <see cref="Delayed"/> a function of nothing that gives it.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record ConstantExpression(SExprBase Source, bool Delayed, SExprBase Written) : FrameExpression
{
    public SExprBase? Value { get; set; }
}

/// <summary>A name that a let in the expression binds.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record LocalExpression(string Name) : FrameExpression;

/// <summary>
/// A function called with what its arguments come to in each row. Where the function is one of the core's that can be
/// worked out over whole columns, it is. <see cref="Member"/> marks a call of a .NET member.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record CallExpression(SExprBase Function, bool Member, ImmutableArray<FrameExpression> Arguments,
    SExprBase Written) : FrameExpression
{
    public override IEnumerable<FrameExpression> Parts => Arguments;
}

[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record IfExpression(FrameExpression Test, FrameExpression Then, FrameExpression Else) : FrameExpression
{
    public override IEnumerable<FrameExpression> Parts => [Test, Then, Else];
}

/// <summary>An and, or an or, which gives the value that decided it, as Lispish's do.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record LogicalExpression(bool Or, ImmutableArray<FrameExpression> Arguments) : FrameExpression
{
    public override IEnumerable<FrameExpression> Parts => Arguments;
}

[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record LetExpression(string Name, FrameExpression Value, FrameExpression Body) : FrameExpression
{
    public override IEnumerable<FrameExpression> Parts => [Value, Body];
}

/// <summary>A key to sort by, largest first.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record DescendingExpression(FrameExpression Key) : FrameExpression
{
    public override IEnumerable<FrameExpression> Parts => [Key];
}

/// <summary>
/// A summary of what an expression comes to over the rows of each group, or of the whole frame. Where it has no
/// argument it counts the rows.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record SummaryExpression(FrameSummaryKind Kind, FrameExpression? Argument, SExprBase Written)
    : FrameExpression
{
    public override IEnumerable<FrameExpression> Parts => Argument is null ? [] : [Argument];
}
