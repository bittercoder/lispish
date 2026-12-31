namespace Lispish;

// What deftype binds its name to.
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record TypeAliasValue(string Name, TypeExpr Type, string? Doc) : SExprBase
{
    internal SourcePosition DefinedAt { get; init; }

    internal override string KindName => "type";

    public override string ToSyntax() => $"#<type {Name}>";
}
