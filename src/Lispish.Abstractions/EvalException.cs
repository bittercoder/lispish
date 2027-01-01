using System.Collections.Immutable;

namespace Lispish;

/// <summary>An error raised while evaluating, carrying the source position of the offending expression.</summary>
public class EvalException(string message, SourcePosition position, Exception? cause)
    : Exception(position.IsKnown ? $"{message} ({Where(position)})" : message, cause)
{
    public EvalException(string message, SourcePosition position) : this(message, position, null)
    {
    }

    public SourcePosition Position { get; } = position;

    private static string Where(SourcePosition at)
    {
        var place = $"line {at.Line}, column {at.Column}";
        return at.File is { } file ? $"{file}, {place}" : place;
    }

    /// <summary>Whether the message already says which macro made the code that failed.</summary>
    internal bool InExpansion { get; init; }

    /// <summary>Whether this refuses a form from before 0.6.0, which leaves the code around it readable.</summary>
    internal bool OldFormRefusal { get; init; }

    /// <summary>Whether this refuses the old way of writing something, which running the code does too.</summary>
    internal bool IsOldForm { get; init; }

    /// <summary>Whether this says that no value can be of a type as written, which check counts as an error.</summary>
    internal bool IsImpossibleType { get; set; }

    /// <summary>A declared type that could be written wider to take what was given, and where it is written.</summary>
    internal (SourcePosition At, string Subject, string Was, string Now)? Widen { get; init; }

    /// <summary>Whether raise-error or throw raised this, to say something about what the code was given.</summary>
    internal bool Deliberate { get; set; }

    /// <summary>What more there is to say than the message does, if anything.</summary>
    public Diagnostic? Details { get; init; }

    /// <summary>
    /// Makes <see cref="Details"/> for an error whose parts take some working out, given where the error is.
    /// </summary>
    internal Func<SourcePosition, Diagnostic>? Explain { get; init; }

    internal Diagnostic? Explained;

    /// <summary>The error in parts, for showing. It is made only when asked for.</summary>
    public Diagnostic Diagnostic
    {
        get
        {
            if (Explained is not null) return Explained;
            var diagnostic = Details ?? Explain?.Invoke(Position)
                // One that nothing has placed, having no call to read, still says what was expected.
                ?? (Blame is null ? null : Hooks.Explain?.Invoke(Blame, false)) ?? new Diagnostic(Detail) { Hint = Blame?.Hint };
            // With no position there is nothing to show a label under, so what a refused value's says is said in words.
            if (Blame is { Fault: not null } && !Position.IsKnown && diagnostic is { Text: null, Primary.Text: { } said })
                diagnostic = diagnostic with { Text = said };
            if (diagnostic.Primary is not { At.IsKnown: true } && Position.IsKnown)
                diagnostic = diagnostic with { Primary = new Label(Position, diagnostic.Primary?.Text) };
            if (InnerException is IOffersFixes offers && Position.IsKnown)
                diagnostic = diagnostic with { Fixes = [.. diagnostic.Fixes, .. Offered(offers, Position)] };
            if (Trace is not null) diagnostic = diagnostic with { Calls = Trace.Calls(CallAt.IsKnown ? CallAt : Position) };
            return Explained = diagnostic;
        }
    }

    // An error is being shown, which a fault in working out its fixes must not stop.
    private static IReadOnlyList<Fix> Offered(IOffersFixes offers, SourcePosition at)
    {
        try
        {
            return [.. offers.FixesFor(at)];
        }
        catch (Exception)
        {
            return [];
        }
    }

    internal CallTrace? Trace;

    /// <summary>For an error shown at an argument, the call that was written in, which the trace need not list.</summary>
    internal SourcePosition CallAt { get; init; }

    /// <summary>
    /// For an error that blames a parameter of a function called from the core library, where there is nothing to show: the
    /// function's scope. It is given a position only once it is out of that.
    /// </summary>
    internal object? Within { get; init; }

    internal EvalException? Rethrown; // what this was thrown again from

    /// <summary>The message without the position suffix.</summary>
    public string Detail { get; } = message;

    /// <summary>Whether it is a built-in's error about how many arguments it was given, until the call is found.</summary>
    internal bool IsMisuse { get; init; }

    /// <summary>For a built-in's error about an argument, until the call it was in has been found.</summary>
    internal Blame? Blame { get; init; }

    /// <summary>
    /// For a function written in .NET to refuse one of its arguments: throw it from the function, and it is shown under
    /// what was written for that argument, with what was expected and what was given.
    /// </summary>
    /// <param name="function">The name the function is called by.</param>
    /// <param name="argument">Which argument is wrong, counting from 0.</param>
    /// <param name="expected">What the function takes there, such as <c>a String</c> or <c>a positive number</c>.</param>
    /// <param name="actual">The argument it was given.</param>
    /// <param name="hint">What to do about it, such as how to write the call.</param>
    public static EvalException BadArgument(
        string function, int argument, string expected, SExprBase actual, string hint) =>
        BadArgument(function, argument, expected, actual, hint, null);

    /// <summary>The same, with a message of the function's own.</summary>
    /// <param name="message">
    /// What <c>catch</c> sees, where "name: expected ..., got ..." would not say what is wrong.
    /// </param>
    public static EvalException BadArgument(
        string function, int argument, string expected, SExprBase actual, string hint, string? message)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentOutOfRangeException.ThrowIfNegative(argument);
        ArgumentNullException.ThrowIfNull(actual);
        return new EvalException(message ?? $"{function}: expected {expected}, got {Hooks.Shown(actual)}", default)
        {
            Blame = new Blame(argument, function, expected, actual) { Hint = hint, LabelsCall = true }
        };
    }

    /// <summary>
    /// As <see cref="BadArgument(string, int, string, SExprBase, string)"/>, for an argument of the right type that is wrong for another reason, such as a
    /// string that is not a URL: the error says what the reason is, in place of what type was expected.
    /// </summary>
    /// <param name="function">The name the function is called by.</param>
    /// <param name="argument">Which argument is wrong, counting from 0.</param>
    /// <param name="actual">The argument it was given.</param>
    /// <param name="message">What <c>catch</c> sees.</param>
    /// <param name="title">The error's title, such as <c>Not a URL</c>.</param>
    /// <param name="label">What to say under the argument.</param>
    /// <param name="hint">What to do about it.</param>
    public static EvalException BadValue(
        string function, int argument, SExprBase actual, string message, string title, string label, string hint)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentOutOfRangeException.ThrowIfNegative(argument);
        ArgumentNullException.ThrowIfNull(actual);
        return new EvalException(message, default)
        {
            Blame = new Blame(argument, function, title, actual) { Hint = hint, LabelsCall = true, Fault = (title, label) }
        };
    }

    /// <summary>
    /// For an error that a built-in module's function gives about a call of it. It is placed once it is out of the module
    /// (see <c>Located</c>).
    /// </summary>
    internal PendingFault? Fault { get; init; }
}
