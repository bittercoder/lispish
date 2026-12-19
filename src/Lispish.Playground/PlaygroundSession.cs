namespace Lispish.Playground;

/// <summary>
/// Runs source text and reports what a terminal would show. Nothing here waits on a task, so it can be used where
/// there is only one thread, as in a browser.
/// </summary>
public sealed class PlaygroundSession
{
    private readonly Action<PlaygroundOutput> _output;
    private State _state;

    /// <param name="output">
    /// Told of each thing to show, in order. It may be told of more after a run has ended, by code that was not awaited.
    /// </param>
    public PlaygroundSession(Action<PlaygroundOutput> output)
    {
        _output = output;
        _state = new State(this);
    }

    /// <summary>The module that input is being evaluated in, for a prompt, or null at the top level.</summary>
    public string? ModuleName => _state.ModuleName;

    /// <summary>What could be typed at the cursor, from what the session has defined and what .NET has.</summary>
    public Completions Complete(string text, int cursor, bool all = false) => _state.Completer.Complete(text, cursor, all);

    /// <summary>Starts again, with nothing defined. What was left running is no longer heard from.</summary>
    public void Reset() => _state = new State(this);

    /// <summary>Whether the text stops inside a list, string or comment, so that more lines should be read.</summary>
    public static bool IsIncomplete(string source)
    {
        try
        {
            Parser.ParseAll(source);
            return false;
        }
        catch (ParseException e)
        {
            return Repl.IsIncomplete(e);
        }
    }

    /// <summary>
    /// The closing brackets to type at the cursor, to finish the forms that are open there, in the order they are typed: none
    /// where the text after it closes them already, and null where something other than a bracket is missing, as inside a
    /// string. Where the text is unfinished elsewhere too, all that the forms at the cursor need.
    /// </summary>
    public static string? Closers(string source, int cursor)
    {
        cursor = Math.Clamp(cursor, 0, source.Length);
        var (before, after) = (source[..cursor], source[cursor..]);
        if (Missing(before) is not { } needed) return null;
        // As many as leave the text needing fewest more: the text after the cursor may close some already, or be unfinished itself.
        var (best, fewest) = (needed, int.MaxValue);
        for (var count = 0; count <= needed.Length; count++)
            if (Missing(before + needed[..count] + after) is { } left && left.Length < fewest)
                (best, fewest) = (needed[..count], left.Length);
        return best;
    }

    // The brackets that text that stops inside a list, map or set is missing.
    private static string? Missing(string source)
    {
        var closers = new System.Text.StringBuilder();
        while (true)
        {
            try
            {
                Parser.ParseAll(source + closers);
                return closers.ToString();
            }
            catch (ParseException e)
            {
                var message = e.Message;
                var at = message.IndexOf(", missing '", StringComparison.Ordinal);
                if (!message.StartsWith("Unterminated", StringComparison.Ordinal) || at < 0 || closers.Length > 1000) return null;
                closers.Append(message[at + ", missing '".Length]);
            }
        }
    }

    /// <summary>
    /// The code laid out to a width, without a final new line, as an editor holds it; null if it does not parse.
    /// </summary>
    public static string? Format(string source, int width)
    {
        try
        {
            return Formatter.Format(source, width).TrimEnd();
        }
        catch (ParseException)
        {
            return null;
        }
    }

    /// <summary>Runs an example on its own.</summary>
    public static Task RunOnceAsync(string source, Action<PlaygroundOutput> output, long? stepLimit = null) =>
        new PlaygroundSession(output).RunAsync(source, stepLimit);

    /// <summary>
    /// Loads assemblies, by name, so that their types are found. A browser has no folder of the runtime's libraries for
    /// them to be found in, so the host names the ones its users are likely to want. Any it hasn't got are passed over.
    /// </summary>
    public static void LoadAssemblies(params string[] names)
    {
        foreach (var name in names)
        {
            try
            {
                System.Reflection.Assembly.Load(new System.Reflection.AssemblyName(name));
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
            }
        }
    }

    /// <summary>
    /// Evaluates each expression in the text in turn, stopping at the first that fails. With a limit of steps, code that
    /// takes more is stopped, as one that never ends would not be otherwise; what it needs to be run again is said.
    /// </summary>
    public async Task RunAsync(string source, long? stepLimit = null)
    {
        var state = _state; // a reset part way through does not move the rest to the new one
        state.LimitSteps(stepLimit);
        ConsoleRouter.SendTo(text => state.Emit(OutputKind.Printed, text));

        IReadOnlyList<SExprBase> expressions;
        try
        {
            expressions = SourceStore.Parse(source);
        }
        catch (ParseException e)
        {
            state.Fail(e);
            return;
        }

        foreach (var expression in expressions)
        {
            try
            {
                await state.Run(expression);
            }
            catch (Exception e) when (StepLimitExceeded.IsIn(e))
            {
                state.Emit(OutputKind.Error,
                    $"Stopped: this took more than {stepLimit} steps without finishing. It is run as you type with a limit; "
                    + "press Run to run it without one.");
                return;
            }
            catch (Exception e) // whatever goes wrong, the page is told rather than the host failing
            {
                state.Fail(e);
                return;
            }
        }
    }

    // What a reset replaces.
    private sealed class State
    {
        private readonly PlaygroundSession _session;
        private readonly Evaluator _evaluator;
        private readonly ReplPager _pager;

        public State(PlaygroundSession session)
        {
            _session = session;
            _evaluator = new Evaluator
            {
                UnhandledAsyncError = error => Fail(error, "Unhandled error in an async function:\n")
            };
            Unavailable.In(_evaluator);
            Completer = new Completer(_evaluator);
            _pager = new ReplPager(new LineWriter(line => Emit(OutputKind.Value, line)), color: false);
        }

        public string? ModuleName { get; private set; }

        public void LimitSteps(long? steps) => _evaluator.LimitSteps(steps);

        public Completer Completer { get; }

        public void Emit(OutputKind kind, string text) => Emit(new PlaygroundOutput(kind, text));

        public void Fail(Exception error, string heading = "")
        {
            var shown = DiagnosticRenderer.Style(error);
            Emit(new PlaygroundOutput(OutputKind.Error, heading + shown.Text)
            {
                Message = error.Message,
                Spans = [..shown.Spans.Select(s => new HighlightSpan(heading.Length + s.Start, s.Length, s.Class))]
            });
        }

        private void Emit(PlaygroundOutput output)
        {
            if (_session._state == this) _session._output(output);
        }

        // The commands of the terminal REPL are recognised wherever they are a whole expression of their own, unless
        // the name has been defined, when it is that which is meant.
        public async Task Run(SExprBase expression)
        {
            switch (CommandName(expression, out var call))
            {
                case "clear" when call.Count == 1:
                    Emit(OutputKind.Clear, "");
                    return;
                case "more" when call.Count == 1:
                    _pager.ShowMore();
                    return;
                case "in-module" when call.Count <= 2:
                    var name = call.Count == 2 ? call[1].ToSyntax() : null;
                    _evaluator.EnterModule(name);
                    ModuleName = name;
                    return;
                case { } head when head.StartsWith("macroexpand", StringComparison.Ordinal):
                    _pager.ShowCode(await _evaluator.EvalAsync(expression));
                    return;
                default:
                    _pager.Show(await _evaluator.EvalAsync(expression));
                    return;
            }
        }

        private string? CommandName(SExprBase expression, out List call)
        {
            call = expression as List ?? new List([]);
            return call is { IsEmpty: false, First: Symbol { Package: null } head } && !_evaluator.IsDefined(head.Name)
                ? head.Name
                : null;
        }
    }

    // The pager writes a line at a time, each of which is something to show.
    private sealed class LineWriter(Action<string> write) : TextWriter
    {
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void WriteLine(string? value) => write(value ?? "");
    }
}
