using Lispish.DebugAdapter;
using Lispish.LanguageServer;

// lispish-dap speaks the Debug Adapter Protocol on standard input and output. What the program prints is sent as
// output events, as standard output carries the protocol.
var status = 0;
var protocol = new JsonRpc(Console.OpenStandardInput(), Console.OpenStandardOutput());
var adapter = new Adapter(protocol);
Console.SetOut(adapter.ProgramOutput("stdout"));
Console.SetError(adapter.ProgramOutput("stderr"));
// The adapter reads requests on this thread, and the program runs on one of its own, with room for the evaluator's recursion.
var main = new Thread(() => status = adapter.Run(), maxStackSize: 16 * 1024 * 1024);
main.Start();
main.Join();
Environment.Exit(status); // a program that is still running does not keep the adapter alive
return status;
