using Lispish;
using Lispish.Web;

// lispish-web [file.lsp...] runs the files in an evaluator that has the web forms (defendpoints, serve), and with no
// file starts a REPL that has them. The plain lispish program is the one to use for anything that does not serve HTTP:
// it needs only the .NET runtime, where this needs ASP.NET Core too.
var files = args;
var thread = new Thread(Run, maxStackSize: 256 * 1024 * 1024);
var exitCode = 0;
thread.Start();
thread.Join();
return exitCode;

void Run()
{
    var evaluator = LispishWeb.NewEvaluator();
    if (files.Length == 0)
    {
        Repl.Run(Console.In, Console.Out, evaluator);
        return;
    }

    try
    {
        foreach (var file in files) evaluator.EvalAll(File.ReadAllText(file));
    }
    catch (EvalException e)
    {
        Console.Error.WriteLine(e.Message);
        exitCode = 1;
    }
}
