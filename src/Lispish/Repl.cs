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
        while (true)
        {
            var line = readLine(pending.Length == 0 ? Prompt : ContinuationPrompt, pending);
            if (line is null)
            {
                output.WriteLine();
                // What was never finished is told of, as it would be in a file.
                if (pending.Length > 0) Unfinished(output, color, pending);
                return;
            }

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
                Report(output, color, () => evaluator.EnterModule(name));
                continue;
            }

            if (command == "(graphics)" || command.StartsWith("(graphics ", StringComparison.Ordinal) && command.EndsWith(')'))
            {
                SetGraphics(output, graphics, command[9..^1].Trim());
                continue;
            }

            if (command == "(more)")
            {
                Report(output, color, pager.ShowMore);
                continue;
            }

            if (command == "(fmt)" || command.StartsWith("(fmt ", StringComparison.Ordinal) && command.EndsWith(')'))
            {
                ShowFormatted(output, color, command[4..^1].Trim(), last);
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
                expressions = SourceStore.Parse(text);
            }
            catch (ParseException e) when (IsIncomplete(e))
            {
                pending = text; // keep reading until the list or string is closed
                continue;
            }
            catch (ParseException e)
            {
                output.WriteLine(DiagnosticRenderer.Render(e, color));
                pending = "";
                continue;
            }
            catch (Exception e)
            {
                output.WriteLine(DiagnosticRenderer.Render(Evaluator.Unexpected(e, null, default), color));
                pending = "";
                continue;
            }

            pending = "";
            last = text;
            foreach (var expression in expressions)
            {
                // An expansion is code to be read, so it is laid out as code.
                var isExpansion = expression is List { IsEmpty: false } call && call.First is Symbol { Package: null } head
                    && head.Name.StartsWith("macroexpand", StringComparison.Ordinal);
                if (tracker is not null) tracker.AtLineStart = true;
                if (!Report(output, color, () =>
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

    private static void Unfinished(TextWriter output, bool color, string text)
    {
        try
        {
            SourceStore.Parse(text);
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
    private static void ShowFormatted(TextWriter output, bool color, string arguments, string last)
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
            output.Write(Formatter.Format(source, width));
        }
        catch (Exception e) when (e is ParseException or IOException or UnauthorizedAccessException)
        {
            if (e is ParseException { Code: { } code } unread && file is not null) unread.Code = code with { Name = file };
            output.WriteLine(DiagnosticRenderer.Render(e, color));
        }
    }

    // Runs something that may fail to evaluate, which printing a lazy sequence can do too.
    private static bool Report(TextWriter output, bool color, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (EvalException e)
        {
            output.WriteLine(DiagnosticRenderer.Render(e, color));
            return false;
        }
        // Nothing should get this far, but whatever does must not end the REPL.
        catch (Exception e)
        {
            output.WriteLine(DiagnosticRenderer.Render(Evaluator.Unexpected(e, null, default), color));
            return false;
        }
    }

    /// <summary>Whether the text stops inside a list, map, set or string, so that more of it is to come.</summary>
    public static bool IsIncomplete(string text)
    {
        try
        {
            Parser.ParseAll(text); // not SourceStore.Parse, which would keep the text of every Enter pressed
            return false;
        }
        catch (ParseException e)
        {
            return IsIncomplete(e);
        }
    }

    internal static bool IsIncomplete(ParseException e) =>
        e.Message.StartsWith("Unterminated", StringComparison.Ordinal);
}
