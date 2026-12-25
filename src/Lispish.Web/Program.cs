using Lispish;
using Lispish.Web;

// lispish-web [file.lsp...] runs the files in an evaluator that has the web forms (defendpoints, serve). A folder or a
// project.lsp, with any arguments after it, runs that project, as no arguments do in a folder that has one. With no
// project it starts a REPL that has the forms, as lispish-web repl always does. The plain lispish program is the one to
// use for anything that does not serve HTTP: it needs only the .NET runtime, where this needs ASP.NET Core too.
var files = CommandLine.Program(args, Directory.GetCurrentDirectory());
var thread = new Thread(Run, maxStackSize: 256 * 1024 * 1024);
var exitCode = 0;
thread.Start();
thread.Join();
return exitCode;

void Run()
{
    var evaluator = LispishWeb.NewEvaluator();
    if (files is null)
    {
        Repl.Run(Console.In, Console.Out, evaluator);
        return;
    }

    if (Directory.Exists(files[0]) || Project.Find(files[0]) is not null)
    {
        exitCode = Script.Run(files[0], files[1..], Console.Error, evaluator, DiagnosticRenderer.ColorsStandardError);
        return;
    }

    try
    {
        foreach (var file in files)
        {
            foreach (var expression in SourceStore.Parse(File.ReadAllText(file), file)) evaluator.Eval(expression);
        }

        evaluator.ReportUnseenFailures();
    }
    // Whatever it is, it is said rather than left to end the process with a stack trace.
    catch (Exception e)
    {
        Console.Error.WriteLine(DiagnosticRenderer.Render(e, DiagnosticRenderer.ColorsStandardError));
        exitCode = 1;
    }
}
