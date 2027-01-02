namespace Lispish;

/// <summary>How an argument is given to a parameter.</summary>
public enum ParameterKind
{
    /// <summary>By its place, and it has to be given.</summary>
    Positional,

    /// <summary>By its place, and it may be left out.</summary>
    Optional,

    /// <summary>By its keyword.</summary>
    Key,

    /// <summary>It takes each argument that is left.</summary>
    Rest
}

/// <summary>Whether what a call does can be seen outside it.</summary>
public enum Effect
{
    /// <summary>It is not known what a call does.</summary>
    Unknown,

    /// <summary>It only works out a result from its arguments.</summary>
    Pure,

    /// <summary>It reads what can change.</summary>
    Reads,

    /// <summary>It changes something.</summary>
    Effects
}

/// <summary>How sure it is that a type is what it says.</summary>
public enum Knowledge
{
    /// <summary>It cannot be told before running.</summary>
    Unknown,

    /// <summary>It was declared, and is checked when it runs.</summary>
    CheckedAtRunTime,

    /// <summary>It is certain before running.</summary>
    Known
}

/// <summary>One parameter of a signature.</summary>
public sealed record Parameter
{
    private Parameter(string written, string name, ParameterKind kind) => (Written, Name, Kind) = (written, name, kind);

    /// <summary>How a signature writes it, such as <c>&amp; colls</c>, <c>[pid]</c> or <c>(sep ",")</c>.</summary>
    public string Written { get; }

    /// <summary>Its name, or the pattern that takes the argument apart.</summary>
    public string Name { get; }

    /// <summary>How an argument is given to it.</summary>
    public ParameterKind Kind { get; }

    /// <summary>What it is when left out, as written; null if it has no default.</summary>
    public string? Default { get; private init; }

    /// <summary>Its type; null if none is declared.</summary>
    public TypeExpr? Type { get; init; }

    /// <summary>What it is for, or null.</summary>
    public string? Doc { get; init; }

    // What was read to make it, where Written leaves some of that out.
    private string? Source { get; init; }

    // Which arguments a parameter of a program's or a library's function lets in; null for a built-in's.
    private Admission? _admission;

    internal Admission? Admission => _admission ??= ReadAdmission();

    private Admission? ReadAdmission()
    {
        if (Source is null) return null;
        try
        {
            return Parser.ParseAll(Source.StartsWith("& ", StringComparison.Ordinal) ? Source[2..] : Source) is [List annotated]
                ? Lispish.Admission.Of(annotated) ?? new Admission(true, true, true)
                : null;
        }
        catch (Exception e) when (e is ParseException or EvalException)
        {
            // A filter that is half-written or wrong, which the definition reports.
            return null;
        }
    }

    // How many arguments it can take, where it is not the rest: "[n [:drop | :slide]]" and "[:width columns]" take two.
    internal int Arguments => Written.StartsWith('[') ? Written.Split(' ').Length - 2 * Written.Split(" | ").Length + 2 : 1;

    /// <summary>
    /// A parameter of a built-in function, written as its signature shows it: <c>x</c>, <c>[x]</c> for one that may be left
    /// out, <c>[:name value]</c> for an option, <c>&amp; xs</c> or <c>x...</c> for the rest, and <c>&amp;key</c> or
    /// <c>&amp;optional</c> before those of that kind.
    /// </summary>
    public static implicit operator Parameter(string written) =>
        written is ['[', not ':', ..] && written.TrimEnd(']').EndsWith("...", StringComparison.Ordinal)
            ? new(written, written.Trim('[', ']', '.'), ParameterKind.Rest)
        : written is ['[', ':', .. var option, ']'] ? new(written, option.Split(' ')[0], ParameterKind.Key)
        : written is ['[', .. var optional, ']'] ? new(written, optional, ParameterKind.Optional)
        : written.StartsWith("& ", StringComparison.Ordinal) ? new(written, written[2..], ParameterKind.Rest)
        : written.EndsWith("...", StringComparison.Ordinal) ? new(written, written[..^3], ParameterKind.Rest)
        : new(written, written.Trim('"'), ParameterKind.Positional);

    // One of a parameter list that a program or a form wrote, where brackets are a pattern and not a sign that the
    // parameter may be left out.
    internal static Parameter Of(string written, ParameterKind kind)
    {
        if (Annotated(written, kind) is { } typed) return typed;
        if (written.StartsWith("& ", StringComparison.Ordinal)) return new(written, written[2..], ParameterKind.Rest);
        if (written.StartsWith("[:", StringComparison.Ordinal)) return new(written, written[2..].Split(' ', ']')[0], ParameterKind.Key);
        if (kind is not (ParameterKind.Optional or ParameterKind.Key) || written is not ['(', .. var inner, ')'])
            return new(written, written, kind);
        var space = inner.IndexOf(' ');
        return space < 0 ? new(written, inner, kind) : new(written, inner[..space], kind) { Default = inner[(space + 1)..] };
    }

    private static bool IsSet(TypeExpr type) =>
        type is ValuesType || type is UnionType { Choices: [var one, var other] } && other.Equals(TypeExpr.Nil) && IsSet(one);

    // (name :type T) or (name default :type T), and "& (name :type T)". Null for any other writing.
    private static Parameter? Annotated(string written, ParameterKind kind)
    {
        var rest = written.StartsWith("& ", StringComparison.Ordinal);
        var list = rest ? written[2..] : written;
        if (!list.StartsWith('(') || !list.Contains(":type", StringComparison.Ordinal)) return null;
        try
        {
            if (Parser.ParseAll(list) is not [List annotated] || !TypeSyntax.IsAnnotated(annotated)) return null;
            var (bare, type) = TypeSyntax.Split(annotated);
            var pair = kind is ParameterKind.Optional or ParameterKind.Key ? bare as List : null;
            var name = pair?.First ?? bare;
            var fallback = pair is { Count: >= 2 } ? pair.Rest.First.ToSyntax() : null;
            var read = TypeSyntax.Read(type);
            // A set of values is too long for a signature, which keeps the name; the values are offered beside it.
            var source = written;
            if (IsSet(read))
                written = (rest ? "& " : "") + (fallback is null ? name.ToSyntax() : $"({name.ToSyntax()} {fallback})");
            return new(written, name.ToSyntax(), rest ? ParameterKind.Rest : kind) { Default = fallback, Type = read, Source = source };
        }
        catch (Exception e) when (e is ParseException or EvalException)
        {
            // Half-written, or not a type: it is shown as it stands.
            return null;
        }
    }

    // In a form, what may be left out or repeats is shown so. Other brackets are the vectors that the form takes.
    internal static Parameter OfForm(string written)
    {
        if (written is ['[', not ':', .., ']'] && !written.Contains(' '))
        {
            var inner = written[1..^1];
            return inner.EndsWith("...", StringComparison.Ordinal)
                ? new(written, inner[..^3], ParameterKind.Rest)
                : new(written, inner, ParameterKind.Optional);
        }

        return written.EndsWith("...", StringComparison.Ordinal) && !written.StartsWith('[')
            ? new(written, written[..^3], ParameterKind.Rest)
            : Of(written, ParameterKind.Positional);
    }

    // The parameter written again with another type.
    internal Parameter Retyped(TypeExpr type)
    {
        var written = TypeSyntax.Annotate(Name, Default, type.ToString());
        return new(Kind == ParameterKind.Rest ? "& " + written : written, Name, Kind) { Default = Default, Type = type, Doc = Doc };
    }

    internal Parameter As(ParameterKind kind)
    {
        if (Kind != ParameterKind.Positional) return this;
        var read = Of(Source ?? Written, kind);
        // A built-in's parameter is given its type beside how it is written.
        return read.Type is null && Type is not null ? read with { Type = Type } : read;
    }
}

/// <summary>
/// How a function, macro or form is called, held as data: what completion, help, checks and errors read. A name that can
/// be called in several ways has one for each.
/// </summary>
public sealed record CallSignature
{
    private const string KeyMarker = "&key";
    private const string OptionalMarker = "&optional";

    /// <summary>A signature of these parameters, in the order written, with their markers among them.</summary>
    public CallSignature(string name, IEnumerable<Parameter> written)
    {
        Name = name;
        var parameters = new List<Parameter>();
        var words = new List<string>();
        var kind = ParameterKind.Positional;
        foreach (var parameter in written)
        {
            words.Add(parameter.Written);
            if (parameter.Written is KeyMarker) kind = ParameterKind.Key;
            else if (parameter.Written is OptionalMarker) kind = ParameterKind.Optional;
            else parameters.Add(kind == ParameterKind.Positional ? parameter : parameter.As(kind));
        }

        (Parameters, Words) = (parameters, words);
    }

    /// <summary>The name that is called.</summary>
    public string Name { get; init; }

    /// <summary>The parameters, without the markers.</summary>
    public IReadOnlyList<Parameter> Parameters { get; }

    // The parameters as a signature writes them, markers included.
    internal IReadOnlyList<string> Words { get; }

    // Each word of the parameter list as a parameter, markers included, from which the signature can be made again.
    internal IEnumerable<Parameter> AsWritten
    {
        get
        {
            var next = 0;
            return Words.Select(word => word is KeyMarker or OptionalMarker ? (Parameter)word : Parameters[next++]);
        }
    }

    /// <summary>The type variables it declares.</summary>
    public IReadOnlyList<string> TypeVariables { get; init; } = [];

    /// <summary>The type of what it returns; null if that is not declared.</summary>
    public TypeExpr? Result { get; init; }

    /// <summary>The rules between its arguments, as <c>declare</c> writes them.</summary>
    public IReadOnlyList<ArgumentRule> Rules { get; init; } = [];

    /// <summary>What a call does besides giving a result.</summary>
    public Effect Effect { get; init; }

    /// <summary>How sure the types are.</summary>
    public Knowledge Knowledge { get; init; }

    /// <summary>Why the result is not known, or null if it is.</summary>
    public string? UnknownBecause => Knowledge == Knowledge.Unknown ? $"{Name} does not say what it returns" : null;

    // What the checker works out that a function gives, where it declares nothing. Only asked where it is shown.
    internal Lazy<string?>? Worked { get; init; }

    internal CallSignature WorkedBy(Func<string?> worked) =>
        CanDeclareResult ? this with { Worked = new(worked) } : this;

    // Whether it is a function of the program's, which could say what it returns and does not.
    internal bool CanDeclareResult { get; init; }

    // Whether a call gives a task, and the result is that of awaiting it.
    internal bool IsAwaited { get; init; }

    // Whether it is how a function is called, rather than a form or a macro, so that it is said what it returns.
    internal bool IsFunction { get; init; }

    // What editing help says of the types, beyond what the signature's own words show; null if there is nothing to say.
    internal string? TypeNote(bool sayUnknown = true)
    {
        var said = new System.Collections.Generic.List<string>();
        if (IsFunction && !Words.Any(w => w.Contains(":type", StringComparison.Ordinal)))
        {
            var typed = Parameters.Where(p => p.Type is { } type && !type.Equals(TypeExpr.Any))
                .Select(p => $"{p.Name.Split(' ')[0]} {p.Type}").ToList();
            if (typed.Count > 0) said.Add($"Types: {string.Join(", ", typed)}.");
        }

        if (Result is { } result && !result.Equals(TypeExpr.Any))
            {
            var gives = IsAwaited ? "Await gives" : "Returns";
            var how = result.Spelling.Because is { } why ? $", as {why}" : result.Spelling.Rule is { } rule ? $", from {rule}" : "";
            var checkedLater = Knowledge == Knowledge.CheckedAtRunTime ? ", checked when it runs" : "";
            said.Add($"{gives} {result}{how}{checkedLater}.");
        }
        else if (Result is null && Worked?.Value is { } worked)
            said.Add($"Returns {worked}.");
        else if (Result is null && IsFunction && sayUnknown)
            said.Add($"Returns: unknown until it runs, as {Name} does not say what it returns."
                + (CanDeclareResult ? " Write :returns and a type after its parameters." : ""));
        return said.Count == 0 ? null : string.Join(' ', said);
    }

    // A result that is declared is known, but for what only running a where test can tell.
    internal CallSignature Returning(TypeExpr? result) => result is null ? this
        : this with { Result = result, Knowledge = IsTested(result) ? Knowledge.CheckedAtRunTime : Knowledge.Known };

    internal static bool IsTested(TypeExpr type) => type switch
    {
        WhereType => true,
        FunctionType f => IsTested(f.Result) || f.Parameters.Any(IsTested) || f.Rest is { } rest && IsTested(rest)
            || f.Keys is { } keys && IsTested(keys),
        NamedType named => named.Arguments.Any(IsTested),
        UnionType union => union.Choices.Any(IsTested),
        IntersectionType all => all.All.Any(IsTested),
        TupleType tuple => tuple.Items.Any(IsTested),
        ShapeType shape => shape.Entries.Any(e => IsTested(e.Type)),
        BoundedType bounded => IsTested(bounded.Type) || bounded.Bounds.Any(b => b.Constraint?.IsBuiltIn != true),
        _ => false
    };

    // The same signature with other parameters, markers included.
    internal CallSignature With(IEnumerable<Parameter> written) => new(Name, written)
    {
        TypeVariables = TypeVariables, Result = Result, Effect = Effect, Knowledge = Knowledge, Doc = Doc,
        DefinedAt = DefinedAt, Rules = Rules, CanDeclareResult = CanDeclareResult, IsFunction = IsFunction, IsAwaited = IsAwaited,
        Worked = Worked
    };

    /// <summary>What it does, or null if that was not written.</summary>
    public string? Doc { get; init; }

    /// <summary>Where it was declared; the default position for one that is built in.</summary>
    public SourcePosition DefinedAt { get; init; }

    // How few and how many arguments it takes.
    internal (int Required, int Most) Arity
    {
        get
        {
            var required = Parameters.Count(p => p.Kind == ParameterKind.Positional);
            return Parameters.Any(p => p.Kind == ParameterKind.Rest) || Words.Contains(KeyMarker)
                ? (required, int.MaxValue)
                : (required, required + Parameters.Where(p => p.Kind != ParameterKind.Positional).Sum(p => p.Arguments));
        }
    }

    internal bool Accepts(int given) => Arity is var (required, most) && given >= required && given <= most;

    /// <summary>The signature as a call is written, such as <c>(map f coll &amp; colls)</c>.</summary>
    public override string ToString() => $"({string.Join(' ', Words.Prepend(Name))})";

    // Of a built-in function's parameters written in one string, as an extension gives them.
    internal static CallSignature Declared(string name, string parameters) =>
        new(name, FormHelp.Parse($"({name} {parameters})").Parameters.Select(word => (Parameter)word));

    // Of the words of a parameter list that was written, where "&" may stand apart from the name after it.
    internal static CallSignature Of(string name, IEnumerable<string> words) =>
        new(name, SignatureHelper.Join(words).Select(word => Parameter.Of(word, ParameterKind.Positional)));

    // Of a signature that a form writes out, such as "(define name expr) or (define (name parameter...) body...)".
    internal static IReadOnlyList<CallSignature> ReadAll(string written) =>
    [
        .. FormHelp.Alternatives(written).Select(FormHelp.Parse).Select(way =>
            new CallSignature(way.Name, way.Parameters.Select(Parameter.OfForm)))
    ];
}
