using Lispish;

// The evaluator recurses on the host stack, so run it on a thread with room for deep (but bounded) recursion.
var repl = new Thread(() => Repl.Run(Console.In, Console.Out), maxStackSize: 256 * 1024 * 1024);
repl.Start();
repl.Join();
