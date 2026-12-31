namespace Lispish;

// What defconstraint binds its name to.
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record ConstraintValue(Constraint Constraint) : AtomBase
{
    internal override string KindName => "constraint";

    public override string ToSyntax() => $"#<constraint {Constraint.Name}>";
}
