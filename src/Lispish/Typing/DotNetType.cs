namespace Lispish;

// A .NET type as it is, such as what a member gives, which only completion asks for.
internal sealed class DotNetType(Type type) : TypeExpr
{
    public Type Type => type;

    private protected override string Spelled() => type.FullName ?? type.Name;

    private protected override (string, IReadOnlyList<TypeExpr>)? Atom => (Spelled(), []);
}
