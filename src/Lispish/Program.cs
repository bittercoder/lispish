using Lispish;

// The evaluator recurses on the host stack, so run it on a thread with room for deep (but bounded) recursion.
var status = 0;
var main = new Thread(() =>
{
    // lispish file.lsp args... runs a file; with no arguments it is a REPL. --errors=json before the file writes errors
    // as data.
    // lispish fmt formats files instead.
    if (args is ["fmt", ..]) status = FormatCommand.Run(args[1..], Console.In, Console.Out, Console.Error);
    else if (CommandLine.Options(args, Console.Out, Console.Error) is { } done) status = done;
    else
    {
        var (json, rest) = Script.ErrorsOption(args);
        if (json is null || json.Value && rest.Length == 0)
        {
            Console.Error.WriteLine("usage: lispish [--errors=json|text] file.lsp [argument ...]");
            status = 2;
        }
        else if (rest.Length > 0)
        {
            var color = DiagnosticRenderer.ColorsStandardError;
            status = Script.Run(rest[0], rest[1..], Console.Error, color: color, json: json.Value);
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
