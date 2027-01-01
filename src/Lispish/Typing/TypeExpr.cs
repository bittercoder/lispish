namespace Lispish;

/// <summary>
/// A type as it is written: what carries it in .NET, and what Lispish knows beyond that, such as a set of values, a bound
/// or whether <c>nil</c> is allowed. Two are equal that are made of the same, whatever names <c>deftype</c> gives them;
/// types that two modules declare by one name are not equal.
/// </summary>
public abstract partial class TypeExpr : IEquatable<TypeExpr>
{
    /// <summary>Anything, <c>nil</c> included.</summary>
    public static readonly TypeExpr Any = new NamedType("Any");

    /// <summary>The type of <c>nil</c>.</summary>
    public static readonly TypeExpr Nil = new NamedType("nil");

    // How it is shown and how it was come by, which travel beside what it means: no relation reads them.
    internal TypeSpelling Spelling { get; private set; } = TypeSpelling.Plain;

    /// <summary>The type as a program writes it: by the name that <c>deftype</c> gave it, if it has one.</summary>
    public sealed override string ToString() => Written();

    private protected abstract string Spelled();

    // The type written out, whatever name it was given.
    internal string WorkedOut => Spelled();

    internal TypeExpr Named(string alias) => Respelled(Spelling with { Alias = alias });

    // Whether nothing is said of the value. A union that deftype or defunion declares may be written as Any.
    internal bool IsUnknown => Declared is null && Equals(Any);

    // The declaration that this is of, which changes nothing of how it is written or compared.
    internal TypeDefUse? Declared { get; private set; }

    internal TypeExpr Declaring(TypeDefUse use) => With(copy => copy.Declared = use);

    internal TypeExpr Computed(string rule) => Respelled(Spelling with { Rule = rule });

    internal TypeExpr Matching(MatchArg match, string rule) => Respelled(Spelling with { Rule = rule, Match = match });

    internal TypeExpr Chosen(string because) =>
        Respelled(Spelling with { Rule = null, Match = null, Because = because });

    private TypeExpr Respelled(TypeSpelling spelling) => With(copy => copy.Spelling = spelling);

    private TypeExpr With(Action<TypeExpr> change)
    {
        var copy = (TypeExpr)MemberwiseClone();
        change(copy);
        return copy;
    }

    private protected static string Applied(string head, IEnumerable<object> rest) => $"({string.Join(' ', rest.Prepend(head))})";
}

/// <summary>A type by its name, with the type arguments applied to it, as in <c>(List Order)</c>.</summary>
public sealed class NamedType(string name, params TypeExpr[] arguments) : TypeExpr
{
    /// <summary>The name, such as <c>Integer</c>, <c>List</c> or <c>System.Uri</c>.</summary>
    public string Name { get; } = name;

    /// <summary>The types it is applied to; none for a plain name.</summary>
    public IReadOnlyList<TypeExpr> Arguments { get; } = arguments;

    /// <inheritdoc/>
    private protected override string Spelled() =>
        Arguments.Count == 0 ? Unnumbered(Shown) : Applied(Unnumbered(Shown), Arguments);

    private string Shown => Name == TypeNames.Task ? "Task" : Name;

    private protected override (string, IReadOnlyList<TypeExpr>)? Atom => (Name, Arguments);
}

/// <summary>A field of a record, with where its type is written, if that can be shown.</summary>
internal sealed record RecordField(string Name, TypeExpr Type, SourcePosition At);

/// <summary>
/// A record or union that the program declares. A record has its fields, whether the text declares it or it has run, and
/// what has run is matched by the very record that was made.
/// </summary>
internal sealed class DeclaredType : TypeExpr
{
    private readonly Lazy<IReadOnlyList<RecordField>>? _written;
    private IReadOnlyList<RecordField>? _made;

    // What has run, or a union that is told apart by its test.
    public DeclaredType(string name, RecordType? record, SExprBase? test) : this(name, record, test, null)
    {
    }

    // A record as the text declares it, for judging before running.
    public DeclaredType(string name, Lazy<IReadOnlyList<RecordField>> fields) : this(name, null, null, fields)
    {
    }

    private DeclaredType(string name, RecordType? record, SExprBase? test, Lazy<IReadOnlyList<RecordField>>? written)
    {
        (Name, Record, Test, _written) = (name, record, test, written);
    }

    public string Name { get; }

    // What a generic union is applied to, which is judged before running and not when it runs.
    public IReadOnlyList<TypeExpr> Arguments { get; private init; } = [];

    public DeclaredType WithArguments(IReadOnlyList<TypeExpr> arguments) =>
        new(Name, Record, Test, _written) { Arguments = arguments, Protocol = Protocol };

    // The protocol that this is, of which more may satisfy as methods are added.
    public string? Protocol { get; init; }

    public RecordType? Record { get; }

    /// <summary>The function that tells a union's values apart.</summary>
    public SExprBase? Test { get; }

    public bool IsRecord => Record is not null || _written is not null;

    // Read from the text alone, so there is no run-time record or test to tell its values by.
    public bool IsOnlyWritten => Record is null && _written is not null;

    /// <summary>The module that declares it, or "" outside any.</summary>
    public string Module => Declared?.Definition.Module ?? "";

    /// <summary>The fields of a record; none for a union.</summary>
    public IReadOnlyList<RecordField> Fields => _written?.Value ?? (Record is null ? [] : _made ??= FieldsOf(Record));

    private static List<RecordField> FieldsOf(RecordType record) =>
    [
        .. record.Fields.Select((name, i) => new RecordField(name,
            i < record.Types.Length && record.Types[i] is { } declared ? declared.Type : Any, default))
    ];

    private protected override string Spelled() => Arguments.Count == 0 ? Name : Applied(Name, Arguments);

    private protected override (string, IReadOnlyList<TypeExpr>)? Atom => (Name, Arguments);
}

/// <summary>A type variable that a signature declares, such as the <c>A</c> of <c>name&lt;A&gt;</c>.</summary>
public sealed class TypeVariable(string name) : TypeExpr
{
    /// <summary>The variable's name.</summary>
    public string Name { get; } = name;

    // The .NET types that where-type holds it to.
    internal IReadOnlyList<string> Constraints { get; init; } = [];

    /// <inheritdoc/>
    private protected override string Spelled() => Name;

    private protected override bool SameParts(TypeExpr other) => other is TypeVariable variable
        && Name == variable.Name && Constraints.SequenceEqual(variable.Constraints);

    private protected override int Hash() => Name.GetHashCode(StringComparison.Ordinal);
}

/// <summary>A fixed number of types, by position.</summary>
public sealed class TupleType(params TypeExpr[] items) : TypeExpr
{
    /// <summary>The type of each item.</summary>
    public IReadOnlyList<TypeExpr> Items { get; } = items;

    /// <inheritdoc/>
    private protected override string Spelled() => Applied("Tuple", Items);

    private protected override bool SameParts(TypeExpr other) => other is TupleType tuple && Items.SequenceEqual(tuple.Items);

    private protected override int Hash() => HashOf(Items);
}

/// <summary>One key of a shape.</summary>
/// <param name="Key">The key, without its colon.</param>
/// <param name="Type">The type of what it holds.</param>
/// <param name="Optional">Whether the key may be missing.</param>
public sealed record ShapeEntry(string Key, TypeExpr Type, bool Optional = false);

/// <summary>Any dictionary that has these keys with values of these types, in the order written.</summary>
public sealed class ShapeType(params ShapeEntry[] entries) : TypeExpr
{
    /// <summary>The keys, in the order written.</summary>
    public IReadOnlyList<ShapeEntry> Entries { get; } = entries;

    private KeywordValue[]? _keys;

    // Each entry's key as a map holds it, made once, as every check of a value looks them up.
    internal KeywordValue[] Keys => _keys ??= [.. Entries.Select(e => new KeywordValue(e.Key))];

    /// <summary>Whether there may be more than these, as the <c>(open {...})</c> columns of a frame say.</summary>
    public bool Open { get; init; }

    /// <inheritdoc/>
    private protected override string Spelled()
    {
        var written = $"{{{string.Join(' ', Entries.Select(e => e.Optional ? $"{Key(e)} (Optional {e.Type})" : $"{Key(e)} {e.Type}"))}}}";
        return Open ? $"(open {written})" : written;

        // A column of a frame may have a name that no keyword spells.
        static string Key(ShapeEntry entry) => KeySpelled(entry.Key);
    }

    private protected override bool SameParts(TypeExpr other) =>
        other is ShapeType shape && Open == shape.Open && Entries.SequenceEqual(shape.Entries);

    private protected override int Hash() => HashOf(Entries);

    internal static string KeySpelled(string key) =>
        key.Any(c => char.IsWhiteSpace(c) || "()[]{}\"';".Contains(c)) ? new StringValue(key).ToSyntax() : ":" + key;
}

/// <summary>One of several types, in the order written. <c>(or T nil)</c> is a <c>T</c> that may be <c>nil</c>.</summary>
public sealed class UnionType(params TypeExpr[] choices) : TypeExpr
{
    /// <summary>The types, in the order written.</summary>
    public IReadOnlyList<TypeExpr> Choices { get; } = choices;

    /// <inheritdoc/>
    private protected override string Spelled() => Applied("or", Choices);

    private protected override bool SameParts(TypeExpr other) => other is UnionType union && Choices.SequenceEqual(union.Choices);

    private protected override int Hash() => HashOf(Choices);
}

/// <summary>All of several types at once, such as two interfaces.</summary>
public sealed class IntersectionType(params TypeExpr[] all) : TypeExpr
{
    /// <summary>The types, in the order written.</summary>
    public IReadOnlyList<TypeExpr> All { get; } = all;

    /// <inheritdoc/>
    private protected override string Spelled() => Applied("and", All);

    private protected override bool SameParts(TypeExpr other) =>
        other is IntersectionType intersection && All.SequenceEqual(intersection.All);

    private protected override int Hash() => HashOf(All);
}

/// <summary>One value of a set, and what is said of it.</summary>
/// <param name="Value">A keyword, string, number, character, boolean or <c>nil</c>.</param>
/// <param name="Description">What it means, or null.</param>
public sealed record TypeValue(SExprBase Value, string? Description = null);

/// <summary>A set of values: <c>one-of</c>, or <c>suggest</c> where other values are taken too.</summary>
public sealed class ValuesType(bool open, params TypeValue[] values) : TypeExpr
{
    /// <summary>Whether the values are offered and not enforced.</summary>
    public bool Open { get; } = open;

    /// <summary>The values, in the order written.</summary>
    public IReadOnlyList<TypeValue> Values { get; } = values;

    // The name of the defenum whose values these are, read before it has run; null for any other set.
    internal string? EnumName { get; init; }

    internal bool IsEnum => EnumName is not null;

    // Whether this is one of the values. A value of an enum is found however it is spelled.
    internal bool Has(SExprBase value) =>
        Values.Any(v => v.Value.Equals(value) || IsEnum && DotNet.SameMember(v.Value, value));

    /// <inheritdoc/>
    private protected override string Spelled() => Applied(Open ? "suggest" : "one-of",
        Values.Select(v => v.Description is null ? v.Value.ToSyntax() : $"({v.Value.ToSyntax()} {new StringValue(v.Description).ToSyntax()})"));

    // An enum is a type of its own, which its name says.
    private protected override bool SameParts(TypeExpr other) => other is ValuesType values && Open == values.Open
        && EnumName == values.EnumName
        && Values.Select(v => v.Value).SequenceEqual(values.Values.Select(v => v.Value));

    private protected override int Hash() => HashOf(Values.Select(v => v.Value));
}

/// <summary>A constraint on a value of a type.</summary>
/// <param name="Name">The constraint, without its colon, such as <c>min</c>.</param>
/// <param name="Values">What it is held to, one for each of the constraint's parameters.</param>
public sealed record Bound(string Name, params IReadOnlyList<SExprBase> Values)
{
    // Null where the type was read without knowing the program's constraints.
    internal Constraint? Constraint { get => _constraint ?? Lispish.Constraint.BuiltIn(Name); init => _constraint = value; }

    private readonly Constraint? _constraint;

    // What runs the check of a program's own, as a function of the value.
    internal SExprBase? Test { get; init; }
}

/// <summary>A type with bounds, such as <c>(Integer :min 0)</c>.</summary>
public sealed class BoundedType(TypeExpr type, params Bound[] bounds) : TypeExpr
{
    /// <summary>The type that is bounded.</summary>
    public TypeExpr Type { get; } = type;

    /// <summary>The bounds, in the order written.</summary>
    public IReadOnlyList<Bound> Bounds { get; } = bounds;

    /// <inheritdoc/>
    private protected override string Spelled()
    {
        var rest = string.Join(' ', Bounds.Select(b => $":{b.Name}{string.Concat(b.Values.Select(v => " " + v.ToSyntax()))}"));
        var type = Type.ToString();
        return type.EndsWith(')') ? $"{type[..^1]} {rest})" : $"({type} {rest})";
    }

    private protected override bool SameParts(TypeExpr other) => other is BoundedType bounded && Type.Equals(bounded.Type)
        && Bounds.Count == bounded.Bounds.Count && Bounds.Zip(bounded.Bounds)
            .All(p => p.First.Name == p.Second.Name && p.First.Values.SequenceEqual(p.Second.Values));

    private protected override int Hash() => HashCode.Combine(Type, Bounds.Count);
}

/// <summary>A type with a test that only running can answer.</summary>
public sealed class WhereType(TypeExpr type, SExprBase test, string description) : TypeExpr
{
    /// <summary>The type the value has before the test.</summary>
    public TypeExpr Type { get; } = type;

    /// <summary>The test, as written.</summary>
    public SExprBase Test { get; } = test;

    /// <summary>What an error says when the test fails.</summary>
    public string Description { get; } = description;

    /// <inheritdoc/>
    private protected override string Spelled() => Applied("where", [Type, Test.ToSyntax(), new StringValue(Description).ToSyntax()]);

    private protected override bool SameParts(TypeExpr other) => other is WhereType where && Type.Equals(where.Type)
        && Test.Equals(where.Test) && Description == where.Description;

    private protected override int Hash() => HashCode.Combine(Type, Description);
}

/// <summary>A function and its result, as <c>(fn [A] B)</c>.</summary>
public sealed class FunctionType(IReadOnlyList<TypeExpr> parameters, TypeExpr result, TypeExpr? rest = null, ShapeType? keys = null) : TypeExpr
{
    /// <summary>The types of the positional parameters.</summary>
    public IReadOnlyList<TypeExpr> Parameters { get; } = parameters;

    /// <summary>The type of each further argument, or null if there are none.</summary>
    public TypeExpr? Rest { get; } = rest;

    /// <summary>The named arguments, or null if there are none.</summary>
    public ShapeType? Keys { get; } = keys;

    /// <summary>What it returns.</summary>
    public TypeExpr Result { get; } = result;

    /// <inheritdoc/>
    private protected override string Spelled()
    {
        var parameters = Parameters.Select(p => p.ToString());
        if (Rest is not null) parameters = parameters.Append($"& {Rest}");
        if (Keys is not null) parameters = parameters.Append($"&key {Keys}");
        return $"(fn [{string.Join(' ', parameters)}] {Result})";
    }

    private protected override bool SameParts(TypeExpr other) => other is FunctionType function
        && Parameters.SequenceEqual(function.Parameters) && Result.Equals(function.Result)
        && Equals(Rest, function.Rest) && Equals(Keys, function.Keys);

    private protected override int Hash() => HashCode.Combine(HashOf(Parameters), Result);
}
