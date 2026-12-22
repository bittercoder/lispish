using Lispish;

// The evaluator recurses on the host stack, so run it on a thread with room for deep (but bounded) recursion.
var status = 0;
var main = new Thread(() =>
{
    // lispish file.lsp args... runs a file; with no arguments it is a REPL.
    // lispish fmt formats files instead.
    if (args is ["fmt", ..]) status = FormatCommand.Run(args[1..], Console.In, Console.Out, Console.Error);
    else if (args.Length > 0)
    {
        var color = DiagnosticRenderer.ColorsStandardError;
        status = Script.Run(args[0], args[1..], Console.Error, color: color);
    }
    else Run();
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
