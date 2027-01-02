namespace Lispish;

// A queue of lispish.stm. What it holds is reached only by the module's own functions, so that only put! adds to it.
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record QueueValue(TRefCell Items, SExprBase Limit, TypeExpr Item, Environment? Scope = null)
    : AtomBase
{
    // The name that the type is written with, as stm/Queue.
    public const string TypeName = "Queue";

    internal override string KindName => TypeName;

    public override string ToSyntax() => Item.Equals(TypeExpr.Any) ? "#<queue>" : $"#<queue {Item}>";

    // A queue is the same as itself only.
    public bool Equals(QueueValue? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}
