using System.Collections.Immutable;

namespace Lispish;

/// <summary>An error raised while evaluating, carrying the source position of the offending expression.</summary>
public class EvalException(string message, SourcePosition position, Exception? cause = null)
    : Exception(position.IsKnown ? $"{message} ({Where(position)})" : message, cause)
{
    public SourcePosition Position { get; } = position;

    /// <summary>What is wrong with what a command was asked to do, which no source shows.</summary>
    internal static EvalException CommandLine(string message, string title, string hint, string? said = null) =>
        new(message, default) { Explain = _ => new Diagnostic(title) { Text = said ?? message, Hint = hint } };

    private static string Where(SourcePosition at)
    {
        var place = $"line {at.Line}, column {at.Column}";
        return at.File is { } file ? $"{file}, {place}" : place;
    }

    /// <summary>Whether the message already says which macro made the code that failed.</summary>
    internal bool InExpansion { get; init; }

    /// <summary>Whether raise-error or throw raised this, to say something about what the code was given.</summary>
    internal bool Deliberate { get; set; }

    /// <summary>The same error, shown at the call of the macro that raised it.</summary>
    internal EvalException RefusedBy(string macro, SourcePosition call)
    {
        var error = this;
        return new EvalException(Detail, call, InnerException)
        {
            InExpansion = true, _trace = _trace,
            Explain = _ =>
            {
                var shown = error.Diagnostic;
                return shown with
                {
                    Primary = new Label(call, shown.Primary?.Text ?? $"the macro {macro} refused this"), Fixes = []
                };
            }
        };
    }

    /// <summary>What more there is to say than the message does, if anything.</summary>
    public Diagnostic? Details { get; init; }

    /// <summary>
    /// Makes <see cref="Details"/> for an error whose parts take some working out, given where the error is.
    /// </summary>
    internal Func<SourcePosition, Diagnostic>? Explain { get; init; }

    private Diagnostic? _explained;

    /// <summary>The error in parts, for showing. It is made only when asked for.</summary>
    public Diagnostic Diagnostic
    {
        get
        {
            if (_explained is not null) return _explained;
            var diagnostic = Details ?? Explain?.Invoke(Position)
                // One that nothing has placed, having no call to read, still says what was expected.
                ?? Blame?.Explain(mapped: false) ?? new Diagnostic(Detail);
            // With no position there is nothing to show a label under, so what a refused value's says is said in words.
            if (Blame is { Fault: not null } && !Position.IsKnown && diagnostic is { Text: null, Primary.Text: { } said })
                diagnostic = diagnostic with { Text = said };
            if (diagnostic.Primary is not { At.IsKnown: true } && Position.IsKnown)
                diagnostic = diagnostic with { Primary = new Label(Position, diagnostic.Primary?.Text) };
            if (InnerException is IOffersFixes offers && Position.IsKnown)
                diagnostic = diagnostic with { Fixes = [.. diagnostic.Fixes, .. Offered(offers, Position)] };
            if (_trace is not null) diagnostic = diagnostic with { Calls = _trace.Calls(CallAt.IsKnown ? CallAt : Position) };
            return _explained = diagnostic;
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

    private CallTrace? _trace;

    /// <summary>For an error shown at an argument, the call that was written in, which the trace need not list.</summary>
    internal SourcePosition CallAt { get; init; }

    /// <summary>
    /// For an error that blames a parameter of a function called from the core library, where there is nothing to show: the
    /// function's scope. It is given a position only once it is out of that.
    /// </summary>
    internal Environment? Within { get; init; }

    internal bool IsWithin(Environment env)
    {
        for (var scope = env; Within is not null && scope is not null; scope = scope.Parent)
            if (scope == Within) return true;
        return false;
    }

    // Called from an exception filter as the error leaves a function, so nothing is done until there is an error. It
    // returns false, to catch nothing.
    internal bool LeavingCall(string? function, SourcePosition at)
    {
        // A call inside the core library, or one that a macro of its wrote of a function for its own use.
        if (!at.IsKnown || function?.StartsWith('%') == true) return false;
        (_trace ??= new CallTrace()).Add(function ?? "a function", at);
        _explained = null;
        return false;
    }

    private EvalException? _rethrown; // what this was thrown again from

    /// <summary>
    /// The same error, to be raised anew. The calls gathered from here on are its own: an error that has been caught can
    /// be thrown or awaited again, maybe by several threads, and the first one's calls have nothing to do with it.
    /// </summary>
    internal EvalException Again(SourcePosition at, bool keepCalls = false)
    {
        var again = At(Position.IsKnown ? Position : at);
        again._trace = keepCalls ? _trace?.Copy() : null;
        again._rethrown = this;
        return again;
    }

    // Called from an exception filter as an error leaves a catch clause. One that throws what was caught straight back
    // carries on where it was, so it keeps the calls made up to there. It returns false, to catch nothing.
    internal bool LeavingCatch(Exception caught)
    {
        if (_rethrown is null || _rethrown != caught) return false;
        _trace = _rethrown._trace?.Copy();
        _explained = null;
        return false;
    }

    /// <summary>The message without the position suffix.</summary>
    public string Detail { get; } = message;

    /// <summary>Whether it is a built-in's error about how many arguments it was given, until the call is found.</summary>
    internal bool IsMisuse { get; init; }

    /// <summary>A built-in given too few arguments or too many, for whatever called it to explain from its signature.</summary>
    internal static EvalException Misused(string message) => new(message, default) { IsMisuse = true };

    /// <summary>For a built-in's error about an argument, until the call it was in has been found.</summary>
    internal Blame? Blame { get; init; }

    /// <summary>An error about one of a built-in's arguments, for whatever called it to place.</summary>
    internal static EvalException Blaming(string message, Blame blame, Exception? cause = null) =>
        new(message, default, cause) { Blame = blame };

    /// <summary>
    /// For a function written in .NET to refuse one of its arguments: throw it from the function, and it is shown under
    /// what was written for that argument, with what was expected and what was given.
    /// </summary>
    /// <param name="function">The name the function is called by.</param>
    /// <param name="argument">Which argument is wrong, counting from 0.</param>
    /// <param name="expected">What the function takes there, such as <c>a String</c> or <c>a positive number</c>.</param>
    /// <param name="actual">The argument it was given.</param>
    /// <param name="hint">What to do about it, such as how to write the call.</param>
    /// <param name="message">
    /// What <c>catch</c> sees, where "name: expected ..., got ..." would not say what is wrong.
    /// </param>
    public static EvalException BadArgument(
        string function, int argument, string expected, SExprBase actual, string hint, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentOutOfRangeException.ThrowIfNegative(argument);
        ArgumentNullException.ThrowIfNull(actual);
        return Blaming(message ?? $"{function}: expected {expected}, got {Blame.Shown(actual)}",
            new Blame(argument, function, expected, actual) { Hint = hint, LabelsCall = true });
    }

    /// <summary>
    /// As <see cref="BadArgument"/>, for an argument of the right type that is wrong for another reason, such as a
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
        return Blaming(message,
            new Blame(argument, function, title, actual) { Hint = hint, LabelsCall = true, Fault = (title, label) });
    }

    /// <summary>The same error, about another of the arguments.</summary>
    internal EvalException Reblame(int argument, int? other = null) =>
        new(Detail, default, InnerException)
        {
            Blame = Blame! with
            {
                Argument = argument,
                Other = Blame.Other is { } side && other is { } moved ? (moved, side.Value, side.Title) : Blame.Other
            },
            _trace = _trace
        };

    /// <summary>
    /// For an error that a built-in module's function gives about a call of it. It is placed once it is out of the module
    /// (see <see cref="Located(Environment, SourcePosition)"/>).
    /// </summary>
    internal CallFault? Fault { get; init; }

    /// <summary>
    /// An error about a call of a function of a built-in module. The caret goes under what the program wrote for the part
    /// at fault, or under the whole call.
    /// </summary>
    internal static EvalException About(string message, CallFault fault, Exception? cause = null) =>
        new(message, default, cause) { Fault = fault };

    /// <summary>
    /// The same error, once it is out of the code that ships with Lispish: under the part of the call it is about where the
    /// program's call is to be had, and otherwise under the whole call.
    /// </summary>
    internal EvalException Located(Environment env, SourcePosition call)
    {
        if (Fault is null) return At(call);

        List? written = null;
        for (var scope = env; scope is not null && written is null; scope = scope.Parent) written = scope.Call;
        return Located(written, call);
    }

    /// <summary>The same, given what was written for the call.</summary>
    internal EvalException Located(List? written, SourcePosition call)
    {
        if (Fault is not { } fault) return At(call);

        var at = fault.At.Find(written)?.Position ?? call;
        return new EvalException(Detail, at, InnerException)
        {
            // The message says which form this is, so it does not say which macro made it as well.
            InExpansion = true, Details = fault.Explain(Detail, written), CallAt = call, _trace = _trace
        };
    }

    /// <summary>The same error, saying which macro made the code that failed.</summary>
    internal EvalException InExpansionOf(string macro)
    {
        var suffix = $" (in expansion of {macro})";

        // Nothing at the call is at fault as written, so it says where to look.
        Diagnostic Said(Diagnostic made) => made with
        {
            Title = made.Title + suffix,
            Primary = made.Primary is { Text: null } primary
                ? primary with { Text = $"in the code that {macro} makes of this" }
                : made.Primary,
            Hint = made.Hint ?? $"(macroexpand-1 '({macro} ...)) shows the code that was made."
        };

        var error = this;
        return new(Detail + suffix, Position, InnerException)
        {
            InExpansion = true,
            Blame = Blame,
            Fault = Fault,
            CallAt = CallAt,
            Within = Within,
            _trace = _trace,
            Explain = _ => Said(error.Diagnostic)
        };
    }

    /// <summary>The same error, at a position. What caused it, if .NET threw something, is kept.</summary>
    internal EvalException At(SourcePosition at) => Fault is not null && at.IsKnown
        ? Located((List?)null, at)
        : new(Detail, at, InnerException)
        {
            Fault = Fault,
            InExpansion = InExpansion, Details = Details, Explain = Explain, Blame = Blame, CallAt = CallAt,
            Deliberate = Deliberate,
            Within = Within, _trace = _trace
        };

    /// <summary>The same error, saying as well which line of a file it happened on.</summary>
    internal EvalException OnLine(string where)
    {
        var error = this;
        return new EvalException($"{Detail} ({where})", Position, InnerException)
        {
            InExpansion = InExpansion, CallAt = CallAt, _trace = _trace,
            Explain = _ =>
            {
                var shown = error.Diagnostic;
                return shown with { Text = $"{(shown.Text is { } text ? text + "\n\n" : "")}It failed on {where}." };
            }
        };
    }

    /// <summary>The same error, placed at a position, to say more when it is shown.</summary>
    internal EvalException Explaining(SourcePosition at, Func<SourcePosition, Diagnostic> explain) =>
        new(Detail, at, InnerException) { Explain = explain, _trace = _trace };

    /// <summary>The same error, placed at a position and saying more.</summary>
    internal EvalException Placed(SourcePosition at, Diagnostic details) =>
        new(Detail, at, InnerException) { Details = details, _trace = _trace };
}
