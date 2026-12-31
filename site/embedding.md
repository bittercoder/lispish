# Embedding Lispish

A .NET program can run Lispish: give it source, add functions written in C#, and call functions that the source
defines. See also [errors in a host program](embedding-errors.md), [native forms](native-forms.md),
[async code, processes and disposal](embedding-lifetime.md) and [serving HTTP](web-services.md#serving-from-c). The C# on
these pages doesn't run in the browser.

```csharp
using Lispish;

using var evaluator = new Evaluator();
evaluator.EvalAll("(defn square [x] (* x x))");

var result = evaluator.EvalAll("(square 12)");
Console.WriteLine(result.ToSyntax()); // 144
```

## Reference the project

You use Lispish from its source, so clone it and add a reference to the interpreter's project:

```sh
git clone https://github.com/bittercoder/lispish.git
dotnet new console -o MyApp
dotnet add MyApp reference lispish/src/Lispish/Lispish.csproj
```

Lispish is built for .NET 11, so your program has to target it too. To use .NET 10, without the .NET union types,
target `net10.0` and set the environment variable `LispishFramework=net10.0` for your `dotnet` commands.

## Run source and read the result

An `Evaluator` holds the definitions. `EvalAll` evaluates every expression in the text and returns the value of the
last one. A later call can use what an earlier one defined. Declare the evaluator with `using`, because it
[has to be disposed](embedding-lifetime.md#disposing-of-an-evaluator).

The result is a `SExprBase`. `ToSyntax()` writes it as Lispish would. To get the .NET value, match on its type:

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
| integer | `IntValue`, or `BigIntValue` if too big for a `long` | `Value` |
| other numbers | `DoubleValue`, `FloatValue`, `DecimalValue`, `ByteValue`, `RatioValue` | `Value`, or `Numerator` and `Denominator` |
| string, character | `StringValue`, `CharacterValue` | `Value`; a character is a `Rune` |
| keyword | `KeywordValue` | `Name`, without the colon |
| `nil`, `true`, `false` | `NilValue`, `BooleanValue` | `Value` of a boolean |
| symbol | `Symbol` | `Name` |
| list | `List` | a collection of `SExprBase` |
| lazy sequence | implements `ISequence` | `TryUncons` returns one item at a time |
| vector | `VectorValue` | `Items`, an `ImmutableArray<SExprBase>` |
| map, set | `MapValue`, `SetValue` | `Items`, an immutable dictionary or hash set |
| atom | `AtomCell` | `Value`; change it with `Set` or `CompareAndSet` |
| tref | `TRefCell` | `Value`; only `dosync` changes it |
| record | `RecordValue` | `Type` and `Values` |
| function | `ClosureValue`, `BuiltinFunction`, `GenericFunction` | pass it to `Call` |
| other .NET object, such as a `mutable-dict` | `DotNetObject` | `Value` |

`Evaluator.IsTruthy(value)` returns `false` for `false` and `nil`, and `true` for anything else.

A lazy sequence runs its code as you read it. It can be endless, and it can throw while you read rather than in
`EvalAll`.

```csharp
using Lispish;

using var evaluator = new Evaluator();
var sequence = (ISequence)evaluator.EvalAll("(map (fn [n] (* n 10)) (list 1 2 3))");

while (sequence.TryUncons(out var item, out var rest))
{
    Console.WriteLine(item.ToSyntax()); // 10, 20, 30
    sequence = rest;
}
```

## Pass values in and out

`Evaluator.FromDotNet` turns a .NET value into a Lispish one. Numbers, strings, booleans and `null` become Lispish
values. Any other object is kept as it is, so Lispish code can use its members.

`Call` calls a Lispish function with these values:

```csharp
using Lispish;

using var evaluator = new Evaluator();
var greet = evaluator.EvalAll("""
    (defn greet [uri times]
      (str (.Host uri) " x" times))
    greet
    """);

var result = evaluator.Call(greet, Evaluator.FromDotNet(new Uri("https://example.com")), Evaluator.FromDotNet(3));
Console.WriteLine(((StringValue)result).Value); // example.com x3
```

`Define` adds a function written in C# to the global scope. It receives the evaluated arguments and returns a
`SExprBase`. It has to check the number and types of the arguments itself. A function with a name the language uses, such
as `println`, is [seen by the program's code only](names.md#names-the-language-already-has).

```csharp
using Lispish;

var prices = new Dictionary<string, decimal> { ["apple"] = 0.5m };

using var evaluator = new Evaluator();
evaluator.Define("price", args => Evaluator.FromDotNet(prices[((StringValue)args[0]).Value]));

var result = evaluator.EvalAll("""(* 4 (price "apple"))""");
Console.WriteLine(((DecimalValue)result).Value); // 2.0
```

What Lispish code prints goes to `Console.Out`, so `Console.SetOut` captures it.
