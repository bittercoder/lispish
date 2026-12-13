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
        Func<string, string, string?>? readLine = null, bool color = false)
    {
        readLine ??= (prompt, _) =>
        {
            output.Write(prompt);
            output.Flush();
            return input.ReadLine();
        };
        evaluator ??= new Evaluator();
        output.WriteLine("Lispish. Type (clear) to clear the screen, (exit) or press Ctrl+D to quit.");

        var pager = new ReplPager(output, color);
        var pending = "";
        while (true)
        {
            var line = readLine(pending.Length == 0 ? Prompt : ContinuationPrompt, pending);
            if (line is null)
            {
                output.WriteLine();
                return;
            }

            var text = pending.Length == 0 ? line : pending + "\n" + line;
            // Commands to the REPL itself, rather than expressions, so only recognised at a fresh prompt.
            var command = pending.Length == 0 ? line.Trim() : "";
            if (command is "(exit)" or "(quit)") return;
            if (command == "(clear)")
            {
                output.Write(ClearScreen);
                continue;
            }

            if (command == "(in-module)" || command.StartsWith("(in-module ", StringComparison.Ordinal) && command.EndsWith(')'))
            {
                var name = command == "(in-module)" ? null : command[11..^1].Trim();
                Report(output, () => evaluator.EnterModule(name));
                continue;
            }

            if (command == "(more)")
            {
                Report(output, pager.ShowMore);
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
                expressions = Parser.ParseAll(text);
            }
            catch (ParseException e) when (IsIncomplete(e))
            {
                pending = text; // keep reading until the list or string is closed
                continue;
            }
            catch (ParseException e)
            {
                output.WriteLine($"Parse error: {e.Message}");
                pending = "";
                continue;
            }

            pending = "";
            foreach (var expression in expressions)
            {
                // An expansion is code to be read, so it is laid out as code.
                var isExpansion = expression is List { IsEmpty: false } call && call.First is Symbol { Package: null } head
                    && head.Name.StartsWith("macroexpand", StringComparison.Ordinal);
                if (!Report(output, () =>
                    {
                        var value = evaluator.Eval(expression);
                        if (isExpansion) pager.ShowCode(value);
                        else pager.Show(value);
                    }))
                    break;
            }
        }
    }

    // Runs something that may fail to evaluate, which printing a lazy sequence can do too.
    private static bool Report(TextWriter output, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (EvalException e)
        {
            output.WriteLine($"Error: {e.Message}");
            return false;
        }
    }

    internal static bool IsIncomplete(ParseException e) =>
        e.Message.StartsWith("Unterminated", StringComparison.Ordinal);
}
