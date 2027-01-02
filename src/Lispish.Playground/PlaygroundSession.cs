namespace Lispish.Playground;

/// <summary>
/// Runs source text and reports what a terminal would show. Nothing here waits on a task, so it can be used where
/// there is only one thread, as in a browser.
/// </summary>
public sealed partial class PlaygroundSession
{
    private readonly Action<PlaygroundOutput> _output;
    private State _state;
    private readonly SameText _editing = new();
    private bool _once; // whether what is run is all there is, so that a fix of it is run from the start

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
    public Completions Complete(string text, int cursor, bool all = false) => _state.Completer.Complete(_editing.Of(text), cursor, all);

    /// <summary>How the call that the cursor is in is written, or null if it is in none that is known.</summary>
    public SignatureLine? Signature(string text, int cursor) => _state.Signatures.At(_editing.Of(text), cursor);

    /// <summary>The signatures of all the calls around the cursor, innermost first.</summary>
    public IReadOnlyList<SignatureLine> Signatures(string text, int cursor) => _state.Signatures.Enclosing(_editing.Of(text), cursor);

    /// <summary>All that is written of a name that completion offered: how it is written, what kind it is and what it does.</summary>
    public NameHelp? Help(string name, string text, int cursor) => _state.Completer.Help(name, _editing.Of(text), cursor);

    /// <summary>Starts again, with nothing defined. What was left running is no longer heard from.</summary>
    public void Reset()
    {
        var old = _state;
        _state = new State(this);
        old.Dispose();
    }

    /// <summary>Whether the text stops inside a list, string or comment, so that more lines should be read.</summary>
    public static bool IsIncomplete(string source) => Repl.IsIncomplete(source);

    /// <summary>The closing brackets to type at the cursor to finish what is open there; see <see cref="Brackets.Closers"/>.</summary>
    public static string? Closers(string source, int cursor) => Brackets.Closers(source, cursor);

    /// <summary>
    /// <see cref="Parinfer.Apply"/> for text that is being typed, which is left alone while a block comment in it is not
    /// ended.
    /// </summary>
    public static Parinfer.Result ParinferTyped(
        Parinfer.Mode mode, string? previous, string text, int cursor, int? previousCursor) =>
        Parinfer.InBlockComment(text)
            ? new Parinfer.Result(text, cursor, false)
            : Parinfer.Apply(mode, previous, text, cursor, previousCursor);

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
        new PlaygroundSession(output) { _once = true }.RunAsync(source, stepLimit);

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
    public Task RunAsync(string source, long? stepLimit = null) => RunAsync(
        source, stepLimit,
        $"Stopped: this took more than {stepLimit} steps without finishing. It is run as you type with a limit; "
        + "press Ctrl+Enter (Cmd+Enter on a Mac) to run it without one.");

    private async Task<bool> RunAsync(string source, long? stepLimit, string stopped)
    {
        var state = _state; // a reset part way through does not move the rest to the new one
        state.MayHaveChanged();
        state.LimitSteps(stepLimit);
        ConsoleRouter.SendTo(text => state.Emit(OutputKind.Printed, text));

        IReadOnlyList<SExprBase> expressions;
        try
        {
            expressions = state.Parse(source);
        }
        catch (ParseException e)
        {
            state.Fail(e, ran: false);
            return false;
        }

        foreach (var expression in expressions)
        {
            try
            {
                await state.Run(expression);
            }
            catch (Exception e) when (StepLimitExceeded.IsIn(e))
            {
                state.Emit(OutputKind.Error, stopped);
                return false;
            }
            catch (Exception e) // whatever goes wrong, the page is told rather than the host failing
            {
                state.Fail(e, at: expression.Position);
                return false;
            }
        }

        return true;
    }

    // What a reset replaces.
    private sealed class State
    {
        private readonly PlaygroundSession _session;
        private readonly Evaluator _evaluator;
        private readonly ReplPager _pager;

        public IReadOnlyList<SExprBase> Parse(string source) => SourceStore.Parse(source);

        public State(PlaygroundSession session)
        {
            _session = session;
            _evaluator = new Evaluator
            {
                UnhandledAsyncError = error => Fail(error, "Unhandled error in an async function:\n"),
                ProcessCrashed = (pid, error) => Fail(error, $"Process {pid.ToSyntax()} crashed:\n"),
                UnseenFailed = said => Emit(OutputKind.Error, said)
            };
            Unavailable.In(_evaluator);
            var worked = SignatureHelper.WorkedAlone(_evaluator);
            Completer = new Completer(_evaluator) { Worked = (text, name) => Worked(worked, text, name) };
            Signatures = new SignatureHelper(_evaluator) { Worked = (text, name) => Worked(worked, text, name) };
            _pager = new ReplPager(new LineWriter(line => Emit(OutputKind.Value, line)), color: false, _evaluator, ShowDisplay);
            _evaluator.DisplaySink = ShowDisplay;
        }

        public string? ModuleName { get; private set; }

        private readonly Dictionary<string, string?> _worked = [];
        private string? _workedIn;
        private bool _ran;

        // What has been run may define more from then on, as what was left running does.
        public void MayHaveChanged() => _ran = true;

        // What a function of the text gives is worked out from all of the text, which is slow for a long one, so it is
        // kept until the text changes. It also depends on what the session has defined, so nothing is kept once it has
        // run anything.
        private string? Worked(Func<string, string, string?> ask, string text, string name)
        {
            if (_ran) return ask(text, name);
            if (!ReferenceEquals(text, _workedIn))
            {
                _worked.Clear();
                _workedIn = text;
            }

            return _worked.TryGetValue(name, out var known) ? known : _worked[name] = ask(text, name);
        }

        public Evaluator Evaluator => _evaluator;

        public void Dispose() => _evaluator.Dispose();

        public void LimitSteps(long? steps) => _evaluator.LimitSteps(steps);

        public Completer Completer { get; }
        public SignatureHelper Signatures { get; }

        public void Emit(OutputKind kind, string text) => Emit(new PlaygroundOutput(kind, text));

        // at is where the form that failed starts, if that is known, and ran is false for source that did not parse.
        public void Fail(Exception error, string heading = "", SourcePosition at = default, bool ran = true)
        {
            SourcePosition? failedAt = ran ? at : null;
            var shown = DiagnosticRenderer.Style(error);
            var note = Unavailable.AboutFiles(error) is { } files ? $"\n\n{files}" : "";
            Emit(new PlaygroundOutput(OutputKind.Error, heading + shown.Text + note)
            {
                Message = error.Message,
                // An array, which is the same empty one as an output without fixes has, so that such are equal.
                Fixes = Correction.Of(error).Where(f => f is { Runnable: true, File: null })
                    .Select(f => (f.Title, Again: _session._once ? (f.Code, Runs: true) : f.Again(failedAt)))
                    .Where(f => f.Again.Runs)
                    .Select(f => new PlaygroundFix(f.Title, f.Again.Code)).ToArray(),
                Spans = [..shown.Spans.Select(s => new HighlightSpan(heading.Length + s.Start, s.Length, s.Class))]
            });
        }

        // What is best drawn is the first form that is not plain text, if there is one.
        private void ShowDisplay(Display display) => Emit(new PlaygroundOutput(OutputKind.Rich, display.PlainText)
        {
            MediaType = (display.Bundle.Count > 1 ? display.Bundle[1] : display.Bundle[0]).Key,
            Bundle = display.Bundle.ToDictionary(e => e.Key, e => e.Value),
            UpdateId = display.UpdateId
        });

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
