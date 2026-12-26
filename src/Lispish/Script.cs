namespace Lispish;

/// <summary>Runs a .lsp file, as the command line does.</summary>
public static class Script
{
    /// <summary>
    /// Evaluates a file, or the main file of a project given as its folder or its project.lsp, with the arguments as
    /// <c>*args*</c>. Returns the exit code.
    /// </summary>
    /// <param name="json">Whether errors are written as <see cref="DiagnosticJson"/>, one to a line.</param>
    public static int Run(
        string path, IReadOnlyList<string> args, TextWriter errors, Evaluator? evaluator = null, bool color = false,
        bool json = false, string program = "lispish")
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
            evaluator.DeprecationWarning = message => writer.WriteLine(DiagnosticJson.Warning(message));
            evaluator.UnhandledCallbackError = error => writer.WriteLine(DiagnosticJson.Render(error, "callback"));
            evaluator.UnseenFlowError = (error, flow, node) =>
                writer.WriteLine(DiagnosticJson.FlowFailed(error, flow, node));
            evaluator.UnseenTaskError = (error, diagnostic, task) =>
                writer.WriteLine(DiagnosticJson.TaskFailed(error, diagnostic, task));
        }

        evaluator.DefineArguments(args);
        evaluator.ReportCallbackErrorsTo(errors, color);
        evaluator.UnseenFailed = errors.WriteLine;
        var project = Project.Find(path);
        if (project is null && Directory.Exists(path))
        {
            var folder = $"{path} is a folder with no {Project.FileName}. Name a .lsp file to run, or add a {Project.FileName} to run the folder.";
            errors.WriteLine(json ? DiagnosticJson.Render(new IOException(folder)) : $"error: {folder}");
            return 1;
        }

        try
        {
            // A project's version is checked and its packages loaded before any of the program is read.
            var file = project is null ? Path.GetFullPath(path) : Project.Open(project, evaluator).Main;
            evaluator.EvalFile(file);
            evaluator.ReportUnseenFailures();
            // A file that was asked for by name is called that. The main file of a project has to be named, as test
            // given the project runs its tests folder.
            var named = path;
            if (project is not null)
                named = Path.GetRelativePath(Directory.GetCurrentDirectory(), file) is var near
                        && !near.StartsWith("..", StringComparison.Ordinal) ? near : file;
            Testing.RefuseTestsAlone(evaluator, [(file, named)], program);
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
