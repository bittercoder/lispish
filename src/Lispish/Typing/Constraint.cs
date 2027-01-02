using System.Text.RegularExpressions;

namespace Lispish;

internal sealed record ConstraintParameter(string Name, TypeExpr Type);

// What narrows a type after a keyword, as :min does Integer. The built-in ones are made here, and a program's by
// defconstraint; both are read, completed and described from this.
internal sealed record Constraint(string name, string? doc, IReadOnlyList<TypeExpr> on, IReadOnlyList<ConstraintParameter> parameters)
{
    public string Name { get; } = name;

    public string? Doc { get; } = doc;

    /// <summary>The types that it narrows.</summary>
    public IReadOnlyList<TypeExpr> On => Reread?.Invoke() ?? on;

    /// <summary>Reads <see cref="On"/> again, as a REPL can give one of its names another type.</summary>
    public Func<IReadOnlyList<TypeExpr>?>? Reread { get; init; }

    public IReadOnlyList<ConstraintParameter> Parameters { get; } = parameters;

    /// <summary>The test of a built-in one, which is safe to run while typing; null for one that only running can answer.</summary>
    public Func<SExprBase, IReadOnlyList<SExprBase>, bool>? Native { get; init; }

    /// <summary>The <c>:check</c> of a program's own; null where it has been read and not run.</summary>
    public Func<SExprBase, IReadOnlyList<SExprBase>, bool>? Run { get; init; }

    /// <summary>The <c>:error</c> of a program's own, which says what a value has to do.</summary>
    public Func<SExprBase, IReadOnlyList<SExprBase>, string>? Says { get; init; }

    /// <summary>
    /// What an editor asks of a program's own, in place of <see cref="Run"/>: it runs the <c>:check</c> where that is
    /// proven pure, and takes the value otherwise.
    /// </summary>
    public Func<SExprBase, IReadOnlyList<SExprBase>, bool>? Proven { get; init; }

    /// <summary>As <see cref="Proven"/>, for <see cref="Says"/>; null from it where nothing may be said.</summary>
    public Func<SExprBase, IReadOnlyList<SExprBase>, string?>? ProvenSays { get; init; }

    /// <summary>The <c>:check</c> and <c>:error</c> as values or as code, from which that is proven.</summary>
    public (SExprBase Check, SExprBase Error)? Source { get; init; }

    public bool IsBuiltIn => Native is not null;

    public string Signature => SignatureAs(Name);

    public IEnumerable<string> Written => Parameters.Select(p => $"({p.Name} :type {p.Type})");

    // By the name that a file gives it, such as v/even through an alias.
    public string SignatureAs(string name) => $"(:{name}{string.Concat(Written.Select(p => " " + p))})";

    // A built-in one is held to the names it lists. A program's own also takes what always converts to one of them.
    public bool Narrows(TypeExpr type, string head) =>
        IsBuiltIn && ClassConstraints.IsOne(Name)
            ? ClassConstraints.CanFollow(ClassConstraints.Beneath(type) is NamedType under ? under.Name : head)
            : On.Any(o => o.Equals(TypeExpr.Any) || o.Equals(new NamedType(head))
            || !IsBuiltIn && (o.Equals(type) || Relations.Fits(type, o)));

    // Whether it can follow a type written by this name. A built-in one asks what a deftype's name stands for.
    public bool Suits(TypeExpr type, string written) =>
        Narrows(type, IsBuiltIn && type is NamedType named ? named.Name : written);

    // How a built-in bound is put on an editor's problem card, before its value.
    public string? Must { get; init; }

    public static readonly IReadOnlyList<Constraint> BuiltIns =
    [
        Number("min", "must be at least", "The smallest number allowed.", (value, least) => value >= least),
        Number("max", "must be at most", "The largest number allowed.", (value, most) => value <= most),
        Length("min-length", "must have a length of at least", "The fewest items or characters allowed.", (length, least) => length >= least),
        Length("max-length", "must have a length of at most", "The most items or characters allowed.", (length, most) => length <= most),
        new("matches", "A regular expression that the text has to match.", [new NamedType("String")],
            [new ConstraintParameter("pattern", new NamedType("String"))])
        {
            Native = static (value, args) => value is StringValue text && args[0] is StringValue pattern
                && Regex.IsMatch(text.Value, pattern.Value, RegexOptions.None, EditorLimits.MatchTimeout)
        },
        OfClass(ClassConstraints.Exact, "Only the class itself, and not what derives from it."),
        OfClass(ClassConstraints.Derived, "Only what derives from the class, and not the class itself.")
    ];

    // Its test is made for the type that it is put on, by ClassConstraints.On.
    private static Constraint OfClass(string name, string doc) =>
        new(name, doc, [new NamedType("Object")], []) { Native = static (_, _) => true };

    public static Constraint? BuiltIn(string name) => BuiltIns.FirstOrDefault(c => c.Name == name);

    private static Constraint Number(string name, string must, string doc, Func<double, double, bool> holds) =>
        new(name, doc, [new NamedType("Integer"), new NamedType("Number")],
            [new ConstraintParameter("n", new NamedType("Number"))])
        {
            Must = must,
            Native = (value, args) => holds(Evaluator.ToDouble(value).CompareTo(Evaluator.ToDouble(args[0])), 0)
        };

    private static Constraint Length(string name, string must, string doc, Func<double, double, bool> holds) =>
        new(name, doc, [.. new[] { "String", "List", "Vector", "Set", "Seq", "Array", "Map" }.Select(n => new NamedType(n))],
            [new ConstraintParameter("n", new NamedType("Integer"))])
        {
            Must = must,
            // The length of a sequence that is made as it is walked is not known without walking it.
            Native = (value, args) => TypeRules.LengthOf(value) is not { } length || holds(length, Evaluator.ToDouble(args[0]))
        };
}
