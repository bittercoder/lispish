using Lispish;

// The evaluator recurses on the host stack, so run it on a thread with room for deep (but bounded) recursion.
var status = 0;
var main = new Thread(() =>
{
    // lispish file.lsp args... runs a file, and a folder or a project.lsp runs that project. With no arguments it runs the
    // project in the current folder, or is a REPL where there is none, as lispish repl always is. --errors=json before
    // the file writes errors as data.
    // lispish fmt formats files instead.
    if (args is ["fmt", ..]) status = FormatCommand.Run(args[1..], Console.In, Console.Out, Console.Error);
    else if (CommandLine.Options(args, Console.Out, Console.Error) is { } done) status = done;
    else
    {
        var (json, rest) = Script.ErrorsOption(args);
        var program = CommandLine.Program(rest, System.Environment.CurrentDirectory);
        // --errors is for running a program, not for the REPL.
        if (json is null || json.Value && program is null)
        {
            Console.Error.WriteLine("usage: lispish [--errors=json|text] file.lsp [argument ...]");
            status = 2;
        }
        else if (program is not null)
        {
            var color = DiagnosticRenderer.ColorsStandardError;
            status = Script.Run(program[0], program[1..], Console.Error, color: color, json: json.Value);
        }
        else Run();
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
        incomplete: Repl.IsIncomplete, continuation: Repl.ContinuationPrompt);
    // Finding every .NET type takes a moment, so start now rather than when the first name is typed.
    _ = Task.Run(() => DotNet.Children(""));
    Repl.Run(Console.In, Console.Out, evaluator, editor.ReadLine, color, Lispish.Terminal.TerminalGraphics.ForConsole(Console.Out));
}
