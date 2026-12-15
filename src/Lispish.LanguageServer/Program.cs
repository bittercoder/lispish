using Lispish.LanguageServer;

// lispish-lsp speaks the Language Server Protocol on standard input and output. Anything for people to read goes to
// standard error, as standard output carries the protocol.
var status = 0;
// The evaluator recurses on the host stack, so run on a thread with room for that, as the lispish command does.
var main = new Thread(
    () => status = new Server(new JsonRpc(Console.OpenStandardInput(), Console.OpenStandardOutput())).Run(),
    maxStackSize: 256 * 1024 * 1024);
main.Start();
main.Join();
return status;
