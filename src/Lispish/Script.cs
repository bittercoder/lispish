namespace Lispish;

/// <summary>Runs a .lsp file, as the command line does.</summary>
public static class Script
{
    /// <summary>Evaluates a file, with the arguments as <c>*args*</c>. Returns the exit code.</summary>
    /// <param name="json">Whether errors are written as <see cref="DiagnosticJson"/>, one to a line.</param>
    public static int Run(
        string path, IReadOnlyList<string> args, TextWriter errors, Evaluator? evaluator = null, bool color = false,
        bool json = false)
    {
        evaluator ??= new Evaluator();
        if (json)
        {
            // What processes and async functions report is written the same way, and a line at a time.
            errors = TextWriter.Synchronized(errors);
            var writer = errors;
            evaluator.ProcessCrashed = (pid, error) =>
                writer.WriteLine(DiagnosticJson.Render(error, "process", pid.ToSyntax()));
            evaluator.UnhandledAsyncError = error => writer.WriteLine(DiagnosticJson.Render(error, "async"));
            evaluator.SharingWarning = message => writer.WriteLine(DiagnosticJson.Warning(message));
            evaluator.UnhandledCallbackError = error => writer.WriteLine(DiagnosticJson.Render(error, "callback"));
            evaluator.UnseenFlowError = (error, flow, node) =>
                writer.WriteLine(DiagnosticJson.FlowFailed(error, flow, node));
            evaluator.UnseenTaskError = (error, diagnostic, task) =>
                writer.WriteLine(DiagnosticJson.TaskFailed(error, diagnostic, task));
        }

        evaluator.DefineArguments(args);
        evaluator.ReportCallbackErrorsTo(errors, color);
        evaluator.UnseenFailed = errors.WriteLine;
        if (Directory.Exists(path))
        {
            var folder = $"{path} is a folder, not a file. Name a .lsp file to run, or use lispish fmt {path} to format the files in it.";
            errors.WriteLine(json ? DiagnosticJson.Render(new IOException(folder)) : $"error: {folder}");
            return 1;
        }

        try
        {
            evaluator.EvalFile(Path.GetFullPath(path));
            evaluator.ReportUnseenFailures();
            return 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(json ? DiagnosticJson.Render(e) : DiagnosticRenderer.Render(e, color));
            return 1;
        }
        // Nothing should get this far, but a stack trace is never what the reader needs.
        catch (Exception e)
        {
            var unexpected = Evaluator.Unexpected(e, null, default);
            errors.WriteLine(json ? DiagnosticJson.Render(unexpected) : DiagnosticRenderer.Render(unexpected, color));
            return 1;
        }
    }

    /// <summary>
    /// Takes --errors=json or --errors=text from before the file. Json is null if the format is not one of those.
    /// </summary>
    internal static (bool? Json, string[] Left) ErrorsOption(string[] args) => args switch
    {
        ["--errors=json", .. var rest] => (true, rest),
        ["--errors=text", .. var rest] => (false, rest),
        [var option, .. var rest] when option.StartsWith("--errors", StringComparison.Ordinal) => (null, rest),
        _ => (false, args)
    };
}
