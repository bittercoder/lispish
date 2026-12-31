namespace Lispish;

// What a shape says of the types of a part: of an expression what it gives, of a bound name what it holds, of a body
// what its last form gives, of a written type name the variable it fills, and of a defined name what it will be.
internal enum PartTypeKind
{
    Expr,
    Binding,
    Body,
    TypeName,
    Define
}

// When names the part whose test the body sees to have passed.
internal sealed record PartType(PartTypeKind Kind, SExprBase Type, string? When = null);

// The types of a macro's shape, as written: they may name types of the program, so they are read where a call is.
internal sealed class ShapeTyping
{
    public List<string> Variables { get; } = [];

    public Dictionary<FormPart, PartType> Parts { get; } = new(ReferenceEqualityComparer.Instance);

    // By the part of a value in a list of names and values, what is said of the name that is bound to it.
    public Dictionary<FormPart, PartType> Names { get; } = new(ReferenceEqualityComparer.Instance);

    public SExprBase? Returns { get; set; }

    public List<(Symbol Name, SExprBase Type)> Introduces { get; } = [];

    // Whether a part is a body, which sees the names that the macro binds without their being written.
    public bool IsBody(FormPart part) => Parts.GetValueOrDefault(part)?.Kind == PartTypeKind.Body;

    // Whether it types what is written, rather than only what the call gives, so that nothing need be expanded.
    public bool TypesParts => Parts.Count > 0 || Names.Count > 0;

    // Whether a written type names something that is asked about, such as a type variable.
    public static bool Mentions(SExprBase type, Func<string, bool> asked) => type switch
    {
        Symbol symbol => asked(symbol.Name),
        List list => list.Any(part => Mentions(part, asked)),
        VectorValue vector => vector.Items.Any(part => Mentions(part, asked)),
        _ => false
    };

    public bool IsEmpty => Parts.Count == 0 && Names.Count == 0 && Returns is null && Introduces.Count == 0;
}
