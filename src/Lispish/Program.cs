using Lispish;
using Lispish.DebugAdapter;
using Lispish.LanguageServer;

// The evaluator recurses on the host stack, so run it on a thread with room for deep (but bounded) recursion.
var status = 0;
var main = new Thread(() =>
{
    switch (CommandLine.Read(Tool.Lispish, args, System.Environment.CurrentDirectory))
    {
        case Command.Repl:
            Run();
            break;
        case Command.Run run:
            var color = DiagnosticRenderer.ColorsStandardError;
            status = Script.Run(run.Path, run.Arguments, Console.Error, color: color, json: run.Json);
            break;
        case Command.Restore restore:
            status = Restore.Run(restore.Path, restore.Locked, Console.Out, Console.Error,
                DiagnosticRenderer.ColorsStandardError);
            break;
        case Command.New made:
            status = New.Run(made.Kind, made.Path, Console.Out, Console.Error, DiagnosticRenderer.ColorsStandardError);
            break;
        case Command.Publish publish:
            status = Publish.Run(publish.Path, publish.To, Console.Out, Console.Error,
                DiagnosticRenderer.ColorsStandardError);
            break;
        case Command.Pack pack:
            status = Pack.Run(pack.Path, pack.To, Console.Out, Console.Error, DiagnosticRenderer.ColorsStandardError);
            break;
        case Command.Check check:
            status = Check.Run(check.Path, Console.Out, Console.Error, DiagnosticRenderer.ColorsStandardError,
                json: check.Json);
            break;
        case Command.Test test:
            status = Testing.Run(test.Path, Console.Out, Console.Error, DiagnosticRenderer.ColorsStandardError);
            break;
        case Command.Upgrade upgrade:
            status = Upgrade.Run(upgrade.Path, upgrade.To, Console.Out, Console.Error,
                DiagnosticRenderer.ColorsStandardError);
            break;
        case Command.Doc doc:
            status = Documentation.Run(doc.Words, doc.Search, Console.Out, Console.Error,
                color: DiagnosticRenderer.ColorsStandardError);
            break;
        case Command.Format format:
            status = FormatCommand.Run(format.Arguments, Console.In, Console.Out, Console.Error,
                terminal: !Console.IsInputRedirected);
            break;
        case Command.Lsp:
            status = Server.Serve();
            break;
        case Command.Dap:
            Adapter.RunOnStandardStreams();
            break;
        case Command.Say say:
            (say.Status == 0 ? Console.Out : Console.Error).WriteLine(say.Text);
            status = say.Status;
            break;
    }
}, maxStackSize: 256 * 1024 * 1024);
main.Start();
main.Join();
return status;

static void Run()
{
    // Editing as you type needs a real terminal; with redirected input or output, lines are read plainly.
    if (Console.IsInputRedirected || Console.IsOutputRedirected)
    {
        Repl.Run(Console.In, Console.Out);
        return;
    }

    var color = string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("NO_COLOR"));
    var evaluator = new Evaluator();
    var completer = new Completer(evaluator);
    var signatures = new SignatureHelper(evaluator);
    var editor = new LineEditor(() => Console.ReadKey(intercept: true), Console.Out, () => Console.WindowWidth, color,
        (text, cursor) => completer.Complete(text, cursor), () => Console.KeyAvailable,
        completeAll: (text, cursor) => completer.Complete(text, cursor, all: true),
        document: (name, text) => completer.Documentation(name, text),
        signature: (text, cursor) => signatures.At(text, cursor),
        parinfer: System.Environment.GetEnvironmentVariable("LISPISH_PARINFER") != "off",
        incomplete: Repl.IsIncomplete, continuation: Repl.ContinuationPrompt)
    {
        Forms = () => evaluator.EditingForms
    };
    // Finding every .NET type takes a moment, so start now rather than when the first name is typed.
    _ = Task.Run(() => DotNet.Children(""));
    Repl.Run(Console.In, Console.Out, evaluator, editor.ReadLine, color, Lispish.Terminal.TerminalGraphics.ForConsole(Console.Out));
}
