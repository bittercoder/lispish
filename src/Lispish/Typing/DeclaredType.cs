namespace Lispish;

/// <summary>A field of a record, with where its type is written, if that can be shown.</summary>
internal sealed record RecordField(string Name, TypeExpr Type, SourcePosition At)
{
    public Admission? Admission { get; init; }
}

// A record, union or protocol that the program declares.
internal abstract class DeclaredType(string name) : TypeExpr
{
    public string Name { get; } = name;

    // Holds the arguments only where there is no declaration to carry them.
    private protected IReadOnlyList<TypeExpr> Unsaid { get; set; } = [];

    // What a generic union or a case of one is applied to, which is judged before running and not when it runs.
    public IReadOnlyList<TypeExpr> Arguments => Declared?.Arguments ?? Unsaid;

    public bool IsRecord => this is RunRecord or WrittenRecord;

    /// <summary>The module that declares it, or "" outside any.</summary>
    public string Module => Declared?.Definition.Module ?? "";

    /// <summary>The fields of a record; none for a union or protocol.</summary>
    public virtual IReadOnlyList<RecordField> Fields => [];

    private protected override string Spelled() => Arguments.Count == 0 ? Name : Applied(Name, Arguments);

    private protected override (string, IReadOnlyList<TypeExpr>)? Atom => (Name, Arguments);
}

// A record as the text declares it, for judging before running. There is nothing to tell its values by at run time.
internal sealed class WrittenRecord(string name, Lazy<IReadOnlyList<RecordField>> fields) : DeclaredType(name)
{
    public override IReadOnlyList<RecordField> Fields => fields.Value;

    // Its arguments are shown by the name that applying them gives it.
    private protected override string Spelled() => Name;
}

// What reify makes of an interface or class that the program declares, which is an object that has only that.
internal sealed class ReifiedType(string name) : DeclaredType(name);

// A declared type that has what tells its values apart when the program runs.
internal abstract class RunType(string name) : DeclaredType(name)
{
    // The record or the test, which two of one declaration share.
    public abstract object ToldBy { get; }

    // Without the spelling and declaration of this one.
    public RunType WithArguments(IReadOnlyList<TypeExpr> arguments)
    {
        var made = Bare();
        made.Unsaid = arguments;
        return made;
    }

    private protected abstract RunType Bare();
}

// A record that has run, which is matched by the very record that was made.
internal sealed class RunRecord(string name, RecordType record) : RunType(name)
{
    private IReadOnlyList<RecordField>? _fields;

    public RecordType Record => record;

    public override object ToldBy => record;

    public override IReadOnlyList<RecordField> Fields => _fields ??=
    [
        .. record.Fields.Select((name, i) => new RecordField(name,
            i < record.Types.Length && record.Types[i] is { } declared ? declared.Type : Any, default)
            { Admission = i < record.Types.Length ? record.Types[i]?.Admission : null })
    ];

    private protected override RunType Bare() => new RunRecord(Name, record);
}

// A declared type that a function tells the values of.
internal abstract class TestedType(string name, SExprBase test) : RunType(name)
{
    public SExprBase Test => test;

    public override object ToldBy => test;
}

internal sealed class DeclaredUnion(string name, SExprBase test) : TestedType(name, test)
{
    private protected override RunType Bare() => new DeclaredUnion(Name, Test);
}

// More may satisfy a protocol as methods are added.
internal sealed class DeclaredProtocol(string name, string protocol, SExprBase test) : TestedType(name, test)
{
    public string Protocol => protocol;

    private protected override RunType Bare() => new DeclaredProtocol(Name, protocol, Test);
}
