namespace Lispish;

// A record as the text declares it, with the type of each field that has one, for judging before running.
internal sealed class RecordStaticType(string name, Lazy<IReadOnlyList<RecordStaticType.Field>> fields) : TypeExpr
{
    internal sealed record Field(string Name, TypeExpr Type, SourcePosition At);

    public string Name => name;

    /// <summary>The module that declares it, or "" outside any.</summary>
    public string Module => Declared?.Definition.Module ?? "";

    public IReadOnlyList<Field> Fields => fields.Value;

    private protected override string Spelled() => name;

    private protected override (string, IReadOnlyList<TypeExpr>)? Atom => (name, []);
}
