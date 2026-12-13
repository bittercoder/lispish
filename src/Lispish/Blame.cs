namespace Lispish;

/// <summary>
/// Which argument of a built-in was at fault, and what it should have been. A built-in knows no more than this: whatever
/// made the call turns it into a diagnostic, underlining the expression that was written for the argument.
/// </summary>
internal sealed record Blame(int Argument, string Function, string Expected, SExprBase Actual)
{
    private const int MaxValue = 400; // characters of a value that are shown

    /// <summary>Whether the function expects this of all its arguments, not only the one at fault.</summary>
    public bool Every { get; init; }

    /// <summary>What <see cref="Function"/> names: a function, or a special form.</summary>
    public string Sort { get; init; } = "function";

    public string? Hint { get; init; }

    /// <summary>For an argument that is wrong for another reason than its type: the title, and what to say under it.</summary>
    public (string Title, string Note)? Fault { get; init; }

    /// <summary>The diagnostic. It is mapped if the argument's own expression can be underlined.</summary>
    public Diagnostic Explain(bool mapped)
    {
        if (Fault is var (title, note))
            return new Diagnostic(title) { Primary = mapped ? new Label(default, note) : null, Hint = Hint };

        var value = Shown(Actual);
        return new Diagnostic("Type mismatch")
        {
            Primary = mapped ? new Label(default, $"this is {Describe(Actual)}") : null,
            ExpectedIntro = Every
                ? $"The {Function} {Sort} expects arguments of this type:"
                : $"The {Function} {Sort} expects this argument to be of this type:",
            Expected = Expected,
            ActualIntro = mapped ? "But this argument has this value:" : "But it was given this value:",
            Actual = value,
            Hint = Hint
        };
    }

    /// <summary>A value as it is shown, cut short if it is very long.</summary>
    internal static string Shown(SExprBase value)
    {
        var written = value.ToSyntax();
        if (written.Length <= MaxValue) return written;
        return written[..(char.IsHighSurrogate(written[MaxValue - 1]) ? MaxValue - 1 : MaxValue)] + "…";
    }

    /// <summary>The Lispish name for the type of a value.</summary>
    public static string TypeName(SExprBase value) => value switch
    {
        RecordValue record => record.Type.Name,
        ByteValue => "Byte",
        IntValue or BigIntValue => "Integer",
        RatioValue => "Ratio",
        DecimalValue => "Decimal",
        FloatValue => "Float",
        DoubleValue => "Double",
        StringValue => "String",
        CharacterValue => "Character",
        Symbol => "Symbol",
        KeywordValue => "Keyword",
        BooleanValue => "Boolean",
        NilValue => "nil",
        DotNetObject { Value: { } inner } => TypeName(inner.GetType()),
        BuiltinFunction or ClosureValue or GenericFunction => "Function",
        ISequence => "List",
        ProtocolValue => "Protocol",
        _ => "value"
    };

    /// <summary>The Lispish name for a .NET type, where it has one.</summary>
    public static string TypeName(Type type) => Type.GetTypeCode(type) switch
    {
        _ when type.IsEnum => DotNet.NameOf(type),
        TypeCode.String => "String",
        TypeCode.Char => "Character",
        TypeCode.Boolean => "Boolean",
        TypeCode.Int32 or TypeCode.Int64 => "Integer",
        TypeCode.Double => "Double",
        TypeCode.Decimal => "Decimal",
        _ => DotNet.NameOf(type)
    };

    internal static string Describe(SExprBase value)
    {
        var name = TypeName(value);
        return value is NilValue ? name : $"{("AEIOU".Contains(name[0]) ? "an" : "a")} {name}";
    }
}
