namespace Lispish;

/// <summary>
/// Which argument of a built-in was at fault, and what it should have been. A built-in knows no more than this: whatever
/// made the call turns it into a diagnostic, underlining the expression that was written for the argument.
/// </summary>
internal sealed partial record Blame(int Argument, string Function, string Expected, SExprBase Actual)
{
    private const int MaxValue = 400; // characters of a value that are shown

    /// <summary>Whether the function expects this of all its arguments, not only the one at fault.</summary>
    public bool Every { get; init; }

    /// <summary>What <see cref="Function"/> names: a function, or a special form.</summary>
    public string Sort { get; init; } = "function";

    public string? Hint { get; init; }

    /// <summary>Whether to say what was given under the call, where the argument itself cannot be underlined.</summary>
    public bool LabelsCall { get; init; }

    /// <summary>
    /// For two arguments that only clash with each other, so that neither is expected: the other one, and what is said
    /// of the two.
    /// </summary>
    public (int Argument, SExprBase Value, string Title)? Other { get; init; }

    /// <summary>For an argument that is wrong for another reason than its type: the title, and what to say under it.</summary>
    public (string Title, string Note)? Fault { get; init; }

    /// <summary>The diagnostic. It is mapped if the argument's own expression can be underlined.</summary>
    public Diagnostic Explain(bool mapped, SourcePosition other = default)
    {
        if (Other is var (argument, value2, heading))
        {
            var (first, second) = argument < Argument ? (value2, Actual) : (Actual, value2);
            return new Diagnostic(heading)
            {
                Primary = mapped ? new Label(default, $"this is {Describe(Actual)}") : null,
                Secondary = mapped && other.IsKnown ? [new Label(other, $"this is {Describe(value2)}")] : [],
                Text = $"{Function} compares two values of one kind, and was given {Shown(first)}, {Describe(first)}, "
                    + $"and {Shown(second)}, {Describe(second)}.",
                Hint = Hint
            };
        }

        if (Fault is var (title, note))
            return new Diagnostic(title)
            {
                Primary = mapped ? new Label(default, note)
                    : LabelsCall ? new Label(default, $"{Function} is given {Shown(Actual)}: {note}") : null,
                Hint = Hint
            };

        var value = Shown(Actual);
        return new Diagnostic("Type mismatch")
        {
            Primary = mapped ? new Label(default, $"this is {Describe(Actual)}")
                : LabelsCall ? new Label(default, $"{Function} is given {Describe(Actual)} in this") : null,
            ExpectedIntro = Every
                ? $"The {Function} {Sort} expects arguments of this type:"
                : $"The {Function} {Sort} expects this argument to be of this type:",
            Expected = Expected,
            ActualIntro = mapped ? "But this argument has this value:" : "But it was given this value:",
            Actual = value,
            Hint = Hint
        };
    }

    /// <summary>The Lispish name for the type of a value.</summary>
    public static string TypeName(SExprBase value) => value switch
    {
        RecordValue record => record.Type.Name,
        ByteValue => "Byte",
        IntValue or BigIntValue => "Integer",
        RatioValue => "Ratio",
        PairValue => "Pair",
        DecimalValue => "Decimal",
        FloatValue => "Float",
        DoubleValue => "Double",
        StringValue => "String",
        CharacterValue => "Character",
        Symbol => "Symbol",
        KeywordValue => "Keyword",
        BooleanValue => "Boolean",
        NilValue => "nil",
        DotNetObject { Value: { } inner } => ObjectTypeName(inner.GetType()),
        TypedValue typed => TypeName(typed.Type),
        BuiltinFunction or ClosureValue or GenericFunction => "Function",
        MacroValue => "Macro",
        MapValue => "Map",
        SetValue => "Set",
        VectorValue => "Vector",
        FrameValue => "Frame",
        GroupedFrameValue => "GroupedFrame",
        LazyFrameValue => "LazyPlan",
        ISequence => "List",
        ProtocolValue => "Protocol",
        ChanValue => "Channel",
        PidValue => "Process",
        RefValue => "Ref",
        AtomCell => "Atom",
        _ => "value"
    };

    // What a .NET object is called when it is what Lispish itself made, or has no name that a program could write.
    private static string ObjectTypeName(Type type)
    {
        if (typeof(Task).IsAssignableFrom(type)) return "Task";
        if (type.IsGenericType && type.GetGenericArguments()[0] == typeof(object))
        {
            if (type.GetGenericTypeDefinition() == typeof(Dictionary<,>)) return "MutableDictionary";
            if (type.GetGenericTypeDefinition() == typeof(HashSet<>)) return "MutableSet";
        }

        return !type.IsVisible && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)
            ? "Sequence"
            : TypeName(type);
    }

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
