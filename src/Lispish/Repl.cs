namespace Lispish;

/// <summary>A read-eval-print loop over any reader/writer, so it can be driven from tests.</summary>
public static class Repl
{
    public const string Prompt = "lispish> ";
    public const string ContinuationPrompt = "......> ";

    // ANSI: home the cursor, clear the screen, then clear the scrollback.
    private const string ClearScreen = "\u001b[H\u001b[2J\u001b[3J";

    /// <param name="readLine">
    /// Shows a prompt and reads a line, given the lines it continues; by default, a plain read from the input.
    /// </param>
    /// <param name="color">Whether to colour results with terminal codes.</param>
    public static void Run(TextReader input, TextWriter output, Evaluator? evaluator = null,
        Func<string, string, string?>? readLine = null, bool color = false, Terminal.TerminalGraphics? graphics = null)
    {
        // print writes to the console without a newline; watch for that so a result can start on a fresh line.
        LineStartWriter? tracker = null;
        var console = Console.Out;
        if (ReferenceEquals(output, console)) Console.SetOut(tracker = new LineStartWriter(console));
        try
        {
            Loop(input, output, evaluator ??= new Evaluator(), readLine, color, tracker, graphics);
            evaluator.ReportUnseenFailures();
        }
        finally
        {
            if (tracker is not null) Console.SetOut(console);
        }
    }

    private static void Loop(TextReader input, TextWriter output, Evaluator? evaluator,
        Func<string, string, string?>? readLine, bool color, LineStartWriter? tracker, Terminal.TerminalGraphics? graphics)
    {
        readLine ??= (prompt, _) =>
        {
            output.Write(prompt);
            output.Flush();
            return input.ReadLine();
        };
        evaluator ??= new Evaluator();
        evaluator.ReportCallbackErrorsTo(output, color);
        evaluator.UnseenFailed = output.WriteLine;
        graphics?.Prepare();
        output.WriteLine("Lispish. Type (clear) to clear the screen, (exit) or press Ctrl+D to quit.");

        var pager = new ReplPager(output, color, evaluator, graphics is null ? null : graphics.Show);
        evaluator.DisplaySink = display => { lock (output) { if (graphics is null) output.WriteLine(display.PlainText); else graphics.Show(display); } };
        var pending = "";
        var last = ""; // what was entered last, which (fmt) formats
        IReadOnlyList<Correction>? fixes = null; // those of the error that the last entry gave, or null if it gave none
        // Where the form being run starts, or null for an entry that could not be read: see Correction.Again.
        SourcePosition? running = default(SourcePosition);
        var failedAt = running;
        // Shows an error, keeping its fixes for (fix).
        void Failed(Exception error)
        {
            output.WriteLine(DiagnosticRenderer.Render(error, color));
            fixes = Correction.Of(error);
            failedAt = running;
            if (Offer(fixes, failedAt) is { } offer) output.WriteLine($"\n{offer}");
        }

        while (true)
        {
            var line = readLine(pending.Length == 0 ? Prompt : ContinuationPrompt, pending);
            if (line is null)
            {
                output.WriteLine();
                // What was never finished is told of, as it would be in a file.
                if (pending.Length > 0) Unfinished(output, color, pending, evaluator.ReplReader);
                return;
            }

            running = default(SourcePosition);
            var text = pending.Length == 0 ? line : pending + "\n" + line;
            // Commands to the REPL itself, rather than expressions, so only recognised at a fresh prompt.
            var command = pending.Length == 0 ? line.Trim() : "";
            if (command is "(exit)" or "(quit)") return;
            // How other REPLs are asked for help, or left. exit alone would only echo the builtin of that name.
            if (command is "exit" or ",exit" or ",quit" or ",q" or ",help" or ":help" or ":quit")
            {
                output.WriteLine("To leave, write (exit) or press Ctrl+D. (doc name) says what a name does, as in (doc map).");
                continue;
            }

            if (command == "(clear)")
            {
                output.Write(ClearScreen);
                continue;
            }

            if (command == "(in-module)" || command.StartsWith("(in-module ", StringComparison.Ordinal) && command.EndsWith(')'))
            {
                var name = command == "(in-module)" ? null : command[11..^1].Trim();
                Report(Failed, () => evaluator.EnterModule(name));
                continue;
            }

            if (command == "(graphics)" || command.StartsWith("(graphics ", StringComparison.Ordinal) && command.EndsWith(')'))
            {
                SetGraphics(output, graphics, command[9..^1].Trim());
                continue;
            }

            if (!evaluator.IsDefined("fix")
                && (command == "(fix)" || command.StartsWith("(fix ", StringComparison.Ordinal) && command.EndsWith(')')))
            {
                if (Chosen(output, fixes, command[4..^1].Trim()) is not { } correction) continue;
                var (corrected, runs) = correction.Again(failedAt);
                if (!runs)
                    output.WriteLine("That code was entered earlier, and running it again could repeat what it does. "
                        + "With the fix it is:\n");
                foreach (var codeLine in corrected.Split('\n')) output.WriteLine($"    {codeLine}");
                if (!runs) continue;
                (text, command) = (corrected, "");
            }

            if (command == "(more)")
            {
                Report(Failed, pager.ShowMore);
                continue;
            }

            if (command == "(fmt)" || command.StartsWith("(fmt ", StringComparison.Ordinal) && command.EndsWith(')'))
            {
                ShowFormatted(output, color, command[4..^1].Trim(), last, evaluator.EditingForms);
                continue;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                pending = "";
                continue;
            }

            IReadOnlyList<SExprBase> expressions;
            try
            {
                var reader = evaluator.ReplReader;
                expressions = SourceStore.Parse(text, null, ref reader);
                evaluator.ReplReader = reader;
            }
            catch (ParseException e) when (IsIncomplete(e))
            {
                pending = text; // keep reading until the list or string is closed
                continue;
            }
            catch (ParseException e)
            {
                running = null;
                Failed(e);
                pending = "";
                continue;
            }
            catch (Exception e)
            {
                Failed(Evaluator.Unexpected(e, null, default));
                pending = "";
                continue;
            }

            pending = "";
            last = text;
            fixes = null;
            foreach (var expression in expressions)
            {
                // An expansion is code to be read, so it is laid out as code.
                var isExpansion = expression is List { IsEmpty: false } call && call.First is Symbol { Package: null } head
                    && head.Name.StartsWith("macroexpand", StringComparison.Ordinal);
                if (tracker is not null) tracker.AtLineStart = true;
                running = expression.Position;
                if (!Report(Failed, () =>
                    {
                        var value = evaluator.Eval(expression);
                        // What print wrote has no newline, so the result would run on from it.
                        if (tracker is { AtLineStart: false }) output.WriteLine();
                        if (isExpansion) pager.ShowCode(value);
                        else pager.Show(value);
                    }))
                    break;
            }
        }
    }

    // What to say under an error of the fixes there are for it, if any of them can be run.
    private static string? Offer(IReadOnlyList<Correction> fixes, SourcePosition? failedAt) =>
        !fixes.Any(f => f is { Runnable: true, File: null }) ? null
        : !fixes.Any(f => f is { Runnable: true, File: null } && f.Again(failedAt).Runs)
            ? fixes.Count == 1 ? "(fix) shows the code with that change made."
            : $"{Choices(fixes.Count)} shows the code with one of these changes made."
        : fixes.Count == 1 ? "(fix) makes that change and runs it."
        : $"{Choices(fixes.Count)} makes one of these changes and runs it.";

    private static string Choices(int count) =>
        Suggest.Join([.. Enumerable.Range(1, Math.Min(count, 3)).Select(n => $"(fix {n})")], "or");

    // The fix that (fix) or (fix n) is to make, or null when there is none, having said why.
    private static Correction? Chosen(TextWriter output, IReadOnlyList<Correction>? fixes, string number)
    {
        if (fixes is null) output.WriteLine("There is nothing to fix: no entry has just failed.");
        else if (fixes.Count == 0) output.WriteLine("The last error has no fix to make. Its hint says what to do.");
        else if (number.Length == 0 && fixes.Count > 1)
        {
            output.WriteLine($"There are {fixes.Count} fixes. Choose one with {Choices(fixes.Count)}:");
            for (var i = 0; i < fixes.Count; i++) output.WriteLine($"  {i + 1}. {fixes[i].Title}");
        }
        else
        {
            var chosen = 1;
            if (number.Length > 0 && (!int.TryParse(number, out chosen) || chosen < 1 || chosen > fixes.Count))
                output.WriteLine(fixes.Count == 1
                    ? "There is 1 fix: write (fix)."
                    : $"There are {fixes.Count} fixes: write (fix n) with n from 1 to {fixes.Count}.");
            else if (fixes[chosen - 1] is { File: { } file } elsewhere)
                output.WriteLine($"That fix is to {Path.GetFileName(file)}, which (fix) does not change: {elsewhere.Title}");
            else if (!fixes[chosen - 1].Runnable)
                output.WriteLine($"That fix has a part to fill in, so type it yourself:\n\n    {fixes[chosen - 1].Code.ReplaceLineEndings("\n    ")}");
            else return fixes[chosen - 1];
        }

        return null;
    }

    private static void Unfinished(TextWriter output, bool color, string text, ILispReader reader)
    {
        try
        {
            SourceStore.Parse(text, null, ref reader);
        }
        catch (ParseException e)
        {
            output.WriteLine(DiagnosticRenderer.Render(e, color));
        }
    }

    // (graphics) says whether images are drawn; (graphics auto), (graphics kitty) and (graphics off) choose.
    private static void SetGraphics(TextWriter output, Terminal.TerminalGraphics? graphics, string mode)
    {
        if (graphics is null)
        {
            output.WriteLine("This terminal has no graphics.");
            return;
        }

        try
        {
            if (mode.Length > 0) graphics.Mode = mode;
            output.WriteLine($"graphics: {graphics.Mode} ({(graphics.Enabled ? "on" : "off")})");
        }
        catch (ArgumentException e)
        {
            output.WriteLine(e.Message);
        }
    }

    // (fmt), (fmt 60), (fmt "file.lsp") and (fmt "file.lsp" 60). Nothing is written to the file.
    private static void ShowFormatted(
        TextWriter output, bool color, string arguments, string last, FormRegistry forms)
    {
        var width = 80;
        var space = arguments.LastIndexOf(' ');
        if (int.TryParse(arguments[(space + 1)..], out var columns) && columns > 0)
        {
            width = columns;
            arguments = arguments[..Math.Max(space, 0)].Trim();
        }

        string? file = null; // for an error to name
        try
        {
            var source = arguments switch
            {
                "" => last.Length > 0 ? last : throw new IOException("Nothing to format yet"),
                ['"', .. var path, '"'] => File.ReadAllText(file = path),
                _ => throw new IOException("Expected (fmt), (fmt width), (fmt \"file\") or (fmt \"file\" width)")
            };
            output.Write(Formatter.Format(source, width, forms));
        }
        catch (Exception e) when (e is ParseException or IOException or UnauthorizedAccessException)
        {
            if (e is ParseException { Code: { } code } unread && file is not null) unread.Code = code with { Name = file };
            output.WriteLine(DiagnosticRenderer.Render(e, color));
        }
    }

    // Runs something that may fail to evaluate, which printing a lazy sequence can do too.
    private static bool Report(Action<Exception> failed, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (EvalException e)
        {
            failed(e);
            return false;
        }
        // Nothing should get this far, but whatever does must not end the REPL.
        catch (Exception e)
        {
            failed(Evaluator.Unexpected(e, null, default));
            return false;
        }
    }

    /// <summary>Whether the text stops inside a list, map, set or string, so that more of it is to come.</summary>
    public static bool IsIncomplete(string text) => IsIncomplete(text, Readers.Lispish);

    internal static bool IsIncomplete(string text, ILispReader reader)
    {
        try
        {
            SourceReading.ReadAll(text, start: reader); // not SourceStore.Parse, which would keep the text of every Enter pressed
            return false;
        }
        catch (ParseException e)
        {
            return IsIncomplete(e);
        }
    }

    internal static bool IsIncomplete(ParseException e) => (e.Reader ?? Readers.Lispish).IsIncomplete(e);
}
