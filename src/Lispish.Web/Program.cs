using Lispish;
using Lispish.Web;

// lispish-web [file.lsp...] runs the files in an evaluator that has the web forms (defendpoints, serve). A folder or a
// project.lsp, with any arguments after it, runs that project, as no arguments do in a folder that has one. With no
// project it starts a REPL that has the forms, as lispish-web repl always does. The plain lispish program is the one to
// use for anything that does not serve HTTP: it needs only the .NET runtime, where this needs ASP.NET Core too.
var command = CommandLine.Read(Tool.LispishWeb, args, Directory.GetCurrentDirectory());
var thread = new Thread(Run, maxStackSize: 256 * 1024 * 1024);
var exitCode = 0;
thread.Start();
thread.Join();
return exitCode;

void Run()
{
    if (command is Command.Say say)
    {
        (say.Status == 0 ? Console.Out : Console.Error).WriteLine(say.Text);
        exitCode = say.Status;
        return;
    }

    if (command is Command.Doc doc)
    {
        exitCode = Documentation.Run(doc.Words, doc.Search, Console.Out, Console.Error, "lispish-web",
            DiagnosticRenderer.ColorsStandardError, LispishWeb.NewEvaluator);
        return;
    }

    if (command is Command.Publish publish)
    {
        exitCode = Publish.Run(publish.Path, publish.To, Console.Out, Console.Error,
            DiagnosticRenderer.ColorsStandardError, LispishWeb.NewEvaluator);
        return;
    }

    if (command is Command.Check check)
    {
        exitCode = Check.Run(check.Path, Console.Out, Console.Error, DiagnosticRenderer.ColorsStandardError,
            LispishWeb.NewEvaluator);
        return;
    }

    if (command is Command.Test test)
    {
        exitCode = Testing.Run(test.Path, Console.Out, Console.Error, DiagnosticRenderer.ColorsStandardError,
            LispishWeb.NewEvaluator);
        return;
    }

    var evaluator = LispishWeb.NewEvaluator();
    if (command is Command.Run run)
    {
        var color = DiagnosticRenderer.ColorsStandardError;
        exitCode = Script.Run(run.Path, run.Arguments, Console.Error, evaluator, color, program: "lispish-web");
        return;
    }

    if (command is not Command.RunFiles { Paths: var files })
    {
        Repl.Run(Console.In, Console.Out, evaluator);
        return;
    }

    try
    {
        // Evaluated as files, as lispish does, so that a path written in one is from the folder it is in.
        foreach (var file in files) evaluator.EvalFile(Path.GetFullPath(file));
        Testing.RefuseTestsAlone(evaluator, [.. files.Select(f => (Path.GetFullPath(f), f))], "lispish-web");

        evaluator.ReportUnseenFailures();
    }
    // Whatever it is, it is said rather than left to end the process with a stack trace.
    catch (Exception e)
    {
        Console.Error.WriteLine(DiagnosticRenderer.Render(e, DiagnosticRenderer.ColorsStandardError));
        exitCode = 1;
    }
}
