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
                try
                {
                    output.WriteLine(Show(evaluator.Eval(expression)));
                }
                catch (EvalException e)
                {
                    output.WriteLine($"Error: {e.Message}");
                    break;
                }
            }
        }
    }

    // A list of .NET members or types is too long to read on one line, so it is written with a member on each.
    private static string Show(SExprBase value) =>
        value is List { IsEmpty: false } list && list.All(Evaluator.IsDotNetDescription)
            ? "(" + string.Join("\n ", list.Select(m => m.ToSyntax())) + ")"
            : value.ToSyntax();

    private static bool IsIncomplete(ParseException e) =>
        e.Message.StartsWith("Unterminated", StringComparison.Ordinal);
}
