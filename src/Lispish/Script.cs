namespace Lispish;

/// <summary>Runs a .lsp file, as the command line does.</summary>
public static class Script
{
    /// <summary>Evaluates a file, with the arguments as <c>*args*</c>. Returns the exit code.</summary>
    public static int Run(
        string path, IReadOnlyList<string> args, TextWriter errors, Evaluator? evaluator = null, bool color = false)
    {
        evaluator ??= new Evaluator();
        evaluator.DefineArguments(args);
        evaluator.ReportCallbackErrorsTo(errors, color);
        evaluator.UnseenFlowFailed = errors.WriteLine;
        try
        {
            evaluator.EvalFile(Path.GetFullPath(path));
            evaluator.ReportUnseenFailures();
            return 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
        // Nothing should get this far, but a stack trace is never what the reader needs.
        catch (Exception e)
        {
            errors.WriteLine(DiagnosticRenderer.Render(Evaluator.Unexpected(e, null, default), color));
            return 1;
        }
    }
}
