namespace Lispish;

// What deftype binds its name to.
internal sealed record TypeAliasValue(string Name, TypeExpr Type, string? Doc) : SExprBase
{
    internal override string KindName => "type";

    public override string ToSyntax() => $"#<type {Name}>";
}
