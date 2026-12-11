namespace Lispish;

/// <summary>A read-eval-print loop over any reader/writer, so it can be driven from tests.</summary>
public static class Repl
{
    public const string Prompt = "lispish> ";
    public const string ContinuationPrompt = "......> ";

    public static void Run(TextReader input, TextWriter output, Evaluator? evaluator = null)
    {
        evaluator ??= new Evaluator();
        output.WriteLine("Lispish. Type (exit) or press Ctrl+D to quit.");

        var pager = new ReplPager(output);
        var pending = "";
        while (true)
        {
            output.Write(pending.Length == 0 ? Prompt : ContinuationPrompt);
            output.Flush();
            var line = input.ReadLine();
            if (line is null)
            {
                output.WriteLine();
                return;
            }

            var text = pending.Length == 0 ? line : pending + "\n" + line;
            if (pending.Length == 0 && line.Trim() is "(exit)" or "(quit)") return;
            if (pending.Length == 0 && line.Trim() == "(more)")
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
                if (!Report(output, () => pager.Show(evaluator.Eval(expression)))) break;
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

    private static bool IsIncomplete(ParseException e) =>
        e.Message.StartsWith("Unterminated", StringComparison.Ordinal);
}
