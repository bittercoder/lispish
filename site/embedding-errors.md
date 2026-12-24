# Errors in a host program

A program that [embeds Lispish](embedding.md) gets errors as .NET exceptions. Text that doesn't parse throws
`ParseException`. An error while code runs throws `EvalException`.

## Catching errors

Both exceptions have a `Diagnostic`. `DiagnosticRenderer` lays it out as
[the script runner does](error-messages.md).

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

An exception thrown by Lispish code, or by a .NET member it calls, is the `InnerException` of an `EvalException`.

An exception thrown by a function that you added with `Define` isn't wrapped. It reaches you as it is, with no line
and column, though Lispish code can still `catch` it. Catch `Exception` too if your functions can fail.
`DiagnosticRenderer.Render` takes any exception.

## Showing the source

`EvalAll` and `EvalAllAsync` keep the source, so that errors can show it. If you evaluate one expression at a time,
parse with `SourceStore.Parse(text, name)` rather than `Parser.ParseAll(text)`, or errors can't show the source. The
name is optional.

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

## Your own errors

A function written in C# can show more than a message: set `Details` on the exception. The evaluator fills in where
the call was.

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

Only the title of a `Diagnostic` is required:

| Part | Shown as |
| --- | --- |
| `Title` | the first line |
| `Primary` | a place in the source, underlined with `^`, with a label |
| `Secondary` | other places, underlined with `-`, with labels |
| `Text` | a paragraph below the source |
| `ExpectedIntro`, `Expected` | a sentence, then an indented value |
| `ActualIntro`, `Actual` | a sentence, then an indented value |
| `Hint` | a paragraph after those |
| `Fixes` | each line as a `Fix` would leave it |
| `Calls` | the "Called from" lines, filled in by the evaluator |

A `Label` underlines the expression that starts at its position. Set `Length` to underline that many characters
instead.

A `Fix` has a `Title`, a list of `Edits` and a `Confidence`. An `Edit` replaces `Length` characters at a position with
new text. `Fix.Apply(source, fix.Edits)` returns the changed source.

An exception can offer fixes by implementing `IOffersFixes`. `Fix.Replace` puts code in place of the expression at a
position, such as the call that failed.

```csharp
using Lispish;

using var evaluator = new Evaluator();
evaluator.Define("paint", args => args[0] is StringValue { Value: "red" } ? args[0] : throw new UnknownColour());

try
{
    evaluator.EvalAll("""(paint "rde")""");
}
catch (EvalException e)
{
    Console.Error.WriteLine(DiagnosticRenderer.Render(e));
}

class UnknownColour() : Exception("there is no such colour"), IOffersFixes
{
    public IEnumerable<Fix> FixesFor(SourcePosition at) =>
        Fix.Replace(at, """(paint "red")""") is { } fix ? [fix] : [];
}
```
