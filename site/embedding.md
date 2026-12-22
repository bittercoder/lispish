# Embedding Lispish

A .NET program can run Lispish: give it source, add functions written in C#, call functions that the source defines,
and show its errors. To serve HTTP from C#, see [Serving HTTP](web-services.md#serving-from-c). The C# on this page does not run in the browser.

## Reference the project

Lispish is used from its source, so clone it and add a reference to the interpreter's project:

```sh
git clone https://github.com/bittercoder/lispish.git
dotnet new console -o MyApp
dotnet add MyApp reference lispish/src/Lispish/Lispish.csproj
```

Lispish is built for .NET 11, so your program has to target it too. To use .NET 10, without the .NET union types, give
`-p:LispishFramework=net10.0` to each `dotnet` command.

## Run source and read the result

An `Evaluator` holds the definitions. `EvalAll` evaluates every expression in the text and gives the value of the last.
What one call defines, the next can use. It is `IDisposable`, so declare it with `using`, or call `Dispose` when you have
finished with it: see [Disposing of an evaluator](#disposing-of-an-evaluator).

```csharp
using Lispish;

using var evaluator = new Evaluator();
evaluator.EvalAll("(define (square x) (* x x))");

var result = evaluator.EvalAll("(square 12)");
Console.WriteLine(result.ToSyntax()); // 144
```

The result is a `SExprBase`. `ToSyntax()` writes it as Lispish would, and matching on its type gives the .NET value:

```csharp
using Lispish;

using var evaluator = new Evaluator();

Console.WriteLine(Describe(evaluator.EvalAll("(+ 1 2)")));            // integer 3
Console.WriteLine(Describe(evaluator.EvalAll("\"hi\"")));              // string hi
Console.WriteLine(Describe(evaluator.EvalAll("(new System.Version 1 2)"))); // .NET Version 1.2

static string Describe(SExprBase value) => value switch
{
    NilValue => "nil",
    BooleanValue b => $"boolean {b.Value}",
    IntValue n => $"integer {n.Value}",
    DoubleValue n => $"double {n.Value}",
    StringValue s => $"string {s.Value}",
    KeywordValue k => $"keyword {k.Name}",
    DotNetObject o => $".NET {o.Value.GetType().Name} {o.Value}",
    _ => value.ToSyntax()
};
```

| Lispish value | Type | What it holds |
| --- | --- | --- |
| integer | `IntValue`, or `BigIntValue` when it is too big for a `long` | `Value` |
| other numbers | `DoubleValue`, `FloatValue`, `DecimalValue`, `ByteValue`, `RatioValue` | `Value`; a ratio has `Numerator` and `Denominator` |
| string, character | `StringValue`, `CharacterValue` | `Value`; a character is a `Rune` |
| keyword | `KeywordValue` | `Name`, without the colon |
| `nil`, `true`, `false` | `NilValue`, `BooleanValue` | `Value` of a boolean |
| list | `List` | a collection of `SExprBase` |
| lazy sequence, as `map` gives | a type that implements `ISequence` | `TryUncons` gives one item at a time |
| vector | `VectorValue` | `Items`, an `ImmutableArray<SExprBase>` |
| map, set | `MapValue`, `SetValue` | `Items`, an `ImmutableDictionary` or `ImmutableHashSet` of `SExprBase` |
| atom | `AtomCell` | `Value`, which changes; `CompareAndSet` and `Set` change it |
| record | `RecordValue` | `Type` and `Values` |
| function | `ClosureValue` or `BuiltinFunction` | give it to `Call` |
| any other .NET object, such as a `mutable-dict` | `DotNetObject` | `Value` |

`Evaluator.IsTruthy(value)` says whether a condition would take the value as true.

A lazy sequence runs its code as it is read, which can be for ever, and can throw then rather than in `EvalAll`:

```csharp
using Lispish;

using var evaluator = new Evaluator();
var sequence = (ISequence)evaluator.EvalAll("(map (lambda (n) (* n 10)) (list 1 2 3))");

while (sequence.TryUncons(out var item, out var rest))
{
    Console.WriteLine(item.ToSyntax()); // 10, 20, 30
    sequence = rest;
}
```

## Pass values in and out

`Evaluator.FromDotNet` turns a .NET value into a Lispish one. Numbers, strings, booleans and `null` become Lispish
values, and any other object is kept as itself, so Lispish code can use its members.

`Call` calls a Lispish function with such values:

```csharp
using Lispish;

using var evaluator = new Evaluator();
var greet = evaluator.EvalAll("""
    (define (greet uri times)
      (str (.Host uri) " x" times))
    greet
    """);

var result = evaluator.Call(greet, Evaluator.FromDotNet(new Uri("https://example.com")), Evaluator.FromDotNet(3));
Console.WriteLine(((StringValue)result).Value); // example.com x3
```

`Define` adds a function written in C# to the global scope. It is given the evaluated arguments, and returns a
`SExprBase`. It has to check the number and types of the arguments itself.

```csharp
using Lispish;

var prices = new Dictionary<string, decimal> { ["apple"] = 0.5m };

using var evaluator = new Evaluator();
evaluator.Define("price", args => Evaluator.FromDotNet(prices[((StringValue)args[0]).Value]));

var result = evaluator.EvalAll("""(* 4 (price "apple"))""");
Console.WriteLine(((DecimalValue)result).Value); // 2.0
```

What Lispish code prints goes to `Console.Out`, so `Console.SetOut` captures it.

## Errors

Text that does not parse throws `ParseException`, and an error while running throws `EvalException`. Both have a
`Diagnostic`, and `DiagnosticRenderer` lays it out as [the script runner does](error-messages.md):

```csharp
using Lispish;

using var evaluator = new Evaluator();
try
{
    evaluator.EvalAll("""(System.Int32:Parse "forty")""");
}
catch (EvalException e)
{
    Console.Error.WriteLine(e.Detail);                    // the message without the line and column
    Console.Error.WriteLine($"line {e.Position.Line}");   // line 1
    Console.Error.WriteLine(e.InnerException?.GetType()); // System.FormatException
    Console.Error.WriteLine(DiagnosticRenderer.Render(e, color: true));
}
catch (ParseException e)
{
    Console.Error.WriteLine($"{e.Detail} at line {e.Line}, column {e.Column}");
    Console.Error.WriteLine(DiagnosticRenderer.Render(e));
}
```

An exception that Lispish code throws, or that a .NET member it calls throws, arrives as the `InnerException` of an
`EvalException`. One thrown by a function you added with `Define` is not wrapped: it arrives as it is, with no line
and column, though Lispish code can still `catch` it. Catch `Exception` too if your functions can fail.
`DiagnosticRenderer.Render` takes any exception.

`EvalAll` and `EvalAllAsync` keep the source, for errors to show it. If you parse and evaluate one expression at a
time, parse with `SourceStore.Parse(text, name)` rather than `Parser.ParseAll(text)`, or the source cannot be shown.
The name is optional.

```csharp
using Lispish;

using var evaluator = new Evaluator();
try
{
    foreach (var expression in SourceStore.Parse("(define x 1)\n(+ x y)", "rules"))
        evaluator.Eval(expression);
}
catch (EvalException e)
{
    Console.Error.WriteLine(DiagnosticRenderer.Render(e));
}
```

## Say more in your own errors

A function written in C# gives more than a message by setting `Details`. The evaluator fills in where the call was.

```csharp
using Lispish;

using var evaluator = new Evaluator();
evaluator.Define("close-order", args => throw new EvalException("order is closed", default)
{
    Details = new Diagnostic("Order is closed") { Hint = "Make a new order." }
});

try
{
    evaluator.EvalAll("(close-order)");
}
catch (EvalException e)
{
    Console.Error.WriteLine(DiagnosticRenderer.Render(e));
}
```

```text
error: Order is closed
  ┌─ input:1:1
  │
1 │ (close-order)
  │ ^^^^^^^^^^^^^

Make a new order.
```

A `Diagnostic` has these parts, all but the title optional:

| Part | Shown as |
| --- | --- |
| `Title` | the first line |
| `Primary` | a place in the source, underlined with `^`, with a label |
| `Secondary` | other places, underlined with `-`, with labels |
| `Text` | a paragraph below the source |
| `ExpectedIntro`, `Expected` | a sentence, then an indented value |
| `ActualIntro`, `Actual` | a sentence, then an indented value |
| `Hint` | a paragraph after those |
| `Calls` | the "Called from" lines, filled in by the evaluator |

A `Label` underlines the expression that starts at its position, or `Length` characters if that is set.

## Code that awaits

`Eval` and `EvalAll` block the calling thread while top-level code [awaits](async.md). If your program has only one
thread, or must not block it, use `EvalAsync` (one expression) or `EvalAllAsync` (source text), which give a
`Task<SExprBase>`:

```csharp
using Lispish;

using var evaluator = new Evaluator();
var result = await evaluator.EvalAllAsync("(await (System.Threading.Tasks.Task:Delay 10)) 42");
Console.WriteLine(result.ToSyntax()); // 42
```

These never wait on a task, including in the files that the code loads or requires. There is one limit: a `load` or
`require` called from inside a function that is not async cannot be suspended, so there, loading a file that awaits at
its top level is an error. The same goes for `load` passed to a function such as `map`. Load or require such files at
the top level, or in an async function.

Calling an async function gives a `DotNetObject` holding a `Task<object>`, whose result is a .NET value:

```csharp
using Lispish;

using var evaluator = new Evaluator();
var call = evaluator.EvalAll("(define-async (answer) 42) (answer)");

var answer = await (Task<object>)((DotNetObject)call).Value;
Console.WriteLine($"{answer} {answer.GetType().Name}"); // 42 Int64
```

An async function given to .NET as a delegate that returns nothing, such as an event handler, can't be waited for, so
an error in it is given to `UnhandledAsyncError`. That writes it to standard error unless you set it:

```csharp
using Lispish;

using var evaluator = new Evaluator
{
    UnhandledAsyncError = error => Console.Error.WriteLine($"handler failed: {error.Message}")
};

evaluator.EvalAll("""
    (define handler
      (cast System.Action
        (async-lambda () (throw (new System.InvalidOperationException "no")))))
    (.Invoke handler)
    """);

await Task.Delay(100); // give the handler time to fail before the program ends
```

## Processes and sharing

These settings are properties of the `Evaluator`. Set them before the program runs.

| Property | What it is for |
| --- | --- |
| `ProcessThreads` | how many threads run the [processes](process-tools.md), one per core unless set; set it before the first one starts |
| `ProcessCrashed` | told of a process that ended with an error; standard error unless set |
| `SharingCheck` | what `spawn` does about an argument, or a variable its function uses, that is not immutable: `Off`, `Warn` (the default) or `Strict`, which makes it an error. A program changes it with `(sharing-check :strict)` |
| `SharingWarning` | told of each one that `Warn` finds; standard error unless set |

```csharp
using Lispish;

using var evaluator = new Evaluator
{
    SharingCheck = SharingCheck.Strict,
    SharingWarning = message => Console.Error.WriteLine(message)
};
```

## Disposing of an evaluator

Dispose of an `Evaluator` that you are finished with. Without that it may never be freed, as .NET keeps the methods of
its classes, and its event handlers, for as long as the process.

```csharp
using Lispish;

using var evaluator = new Evaluator();
evaluator.EvalAll("(defclass Greeter (static Hello () string \"hello\"))");
```

Disposing it:

- ends its [processes](processes.md), and it runs no more code: `EvalAll`, `Call` and the like throw
  `ObjectDisposedException`. Code that another thread is already running is not interrupted.
- removes the handlers that `add!` gave to events.
- cuts its delegates and class methods from it. Calling one throws `ObjectDisposedException`, except that one that
  returns nothing does nothing, as nothing would catch what a timer or event handler threw.
- unloads the .NET types it made, once your program holds no object of theirs.

The types are loaded in a collectible assembly load context that belongs to the evaluator. Some tools can't use those,
such as ones that compile code against your types while the program runs. Set
`DefaultAssemblyLoadContext = AssemblyLoadContextKind.Default` on the evaluator, or say so for one class, and its types
last as long as the process. A class there can't use one that is in a collectible context.

```lisp no-run
(defclass Note
  (:assembly-load-context :default)
  (property Text string))
```

