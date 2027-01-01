namespace Lispish;

public abstract partial class TypeExpr
{
    /// <inheritdoc/>
    public bool Equals(TypeExpr? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;
        if (Atom is not { } one) return SameParts(other);
        if (other.Atom is not { } two) return false;
        var arguments = Applied(one.Arguments);
        var others = other.Applied(two.Arguments);
        return SameName(one.Name, two.Name) && !OfTwoModules(Module, other.Module) && arguments.SequenceEqual(others);
    }

    /// <inheritdoc/>
    public sealed override bool Equals(object? obj) => Equals(obj as TypeExpr);

    /// <inheritdoc/>
    public sealed override int GetHashCode() => Hash();

    // The name and arguments of a type that is known by them, however it was read; null for one that is made of parts.
    private protected virtual (string Name, IReadOnlyList<TypeExpr> Arguments)? Atom => null;

    // For a type that is made of parts.
    private protected virtual bool SameParts(TypeExpr other) => false;

    private protected virtual int Hash() => Atom is { } atom
        ? HashCode.Combine(Unnumbered(atom.Name), Applied(atom.Arguments).Count)
        : 0;

    private protected static int HashOf<T>(IEnumerable<T> items)
    {
        var hash = new HashCode();
        foreach (var item in items) hash.Add(item);
        return hash.ToHashCode();
    }

    // A generic union is applied in its declaration where nothing else writes it.
    private IReadOnlyList<TypeExpr> Applied(IReadOnlyList<TypeExpr> own) => own.Count > 0 ? own : Declared?.Arguments ?? [];

    private protected virtual TypeDefUse? Declaration => Declared;

    // The module that declares it, or null where nothing says which does.
    private string? Module => Declaration is { Definition: { Kind: not TypeDefKind.Choice } definition }
        ? definition.Module
        : null;

    // As each is written, with the module before those that would otherwise read alike.
    private protected static IEnumerable<string> Distinguished(IReadOnlyList<TypeExpr> types)
    {
        var written = types.Select(t => t.ToString()!).ToList();
        if (written.Distinct().Count() == written.Count) return written;
        return written.Select((one, i) => types[i].Module is { Length: > 0 } module
            && written.Where((other, j) => other == one && !types[j].Equals(types[i])).Any()
                ? $"{module}/{one}"
                : one);
    }

    // Types of one name in two modules are two types. A module that is not known rules nothing out.
    internal static bool OfTwoModules(string? one, string? other) =>
        one is { Length: > 0 } && other is { Length: > 0 } && one != other;

    // A name with a number is also found by the name alone, but two numbers are two declarations.
    private static bool SameName(string one, string other) => one == other
        || Unnumbered(one) == Unnumbered(other) && (!one.Contains('#') || !other.Contains('#'));

    // A type that a program declares is found by its name and a number, which the program did not write.
    private protected static string Unnumbered(string name)
    {
        var number = name.IndexOf('#');
        if (number < 0) return name;
        var end = number + 1;
        while (end < name.Length && char.IsAsciiDigit(name[end])) end++;
        return name[..number] + name[end..];
    }
}
