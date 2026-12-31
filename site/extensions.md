# Writing an extension

An *extension* is a .NET class that adds to an evaluator: functions, [special forms](native-forms.md) and Lispish code
of its own. Use one to give programs access to your library.

```csharp
public sealed class Inventory : ILispishExtension
{
    private readonly ConcurrentDictionary<string, long> _stock = [];

    public string Name => "inventory";

    public void Register(LispishRegistrar lispish)
    {
        lispish.Function("stock", args => new IntValue(_stock.GetValueOrDefault(Item("stock", args))),
            "item", "Returns how many of the item are in stock.");

        lispish.Function("restock", args =>
        {
            var item = Item("restock", args);
            if (args[1] is not IntValue count)
                throw EvalException.BadArgument("restock", 1, "an Integer", args[1],
                    "Give a whole number, as in (restock \"apple\" 3).");
            return new IntValue(_stock.AddOrUpdate(item, count.Value, (_, had) => had + count.Value));
        }, "item count", "Adds to the stock of the item, and returns the new total.");

        lispish.AsyncFunction("price", async args =>
        {
            var item = Item("price", args);
            await Task.Delay(10); // as a call to a service would
            return new IntValue(item.Length);
        }, "item", "Looks up the price of the item.");

        lispish.Source("inventory.lsp", """
            (defn in-stock?
              "Returns true if there is at least one of the item."
              [item]
              (> (stock item) 0))

            (defmacro when-in-stock [item & body]
              "Evaluates the body if the item is in stock."
              (declare (shape item & body))
              `(when (in-stock? ~item) ~@body))
            """);
    }

    private static string Item(string function, IReadOnlyList<SExprBase> args) =>
        args[0] is StringValue name
            ? name.Value
            : throw EvalException.BadArgument(function, 0, "a String", args[0],
                "Give the item's name in quotes, such as \"apple\".");
}
```

A host gives the extension to an evaluator with `Use`, before it runs code that needs it:

```csharp
using var evaluator = new Evaluator();
evaluator.Use(new Inventory());
evaluator.EvalAll("""
    (restock "apple" 3)
    (when-in-stock "apple"
      (println (await (price "apple"))))
    """);
```

The program prints `5`.

## The package

An extension's project references the `lispish.abstractions` package, which releases from 0.4.0 publish:

```sh
dotnet add package lispish.abstractions
```

It holds the values, errors, native forms and extension API, and none of the interpreter. It targets .NET 10, so your
project can target .NET 10 or 11. The host also needs Lispish, which you
[reference from its source](embedding.md#reference-the-project).

From 1.0, an extension built against one 1.x release will run on a later one without rebuilding. Before 1.0, a release
can break it, and the changelog says so. The host's release has to be the same as the package's or later.

## What you can add

`Function` adds a function. Its signature lists the parameters, such as `item count` or `x & more`. A call with too few
or too many arguments is an error, and `(doc restock)` shows the signature.

`AsyncFunction` adds a function that returns a task. A program waits for it with `await`.

`Source` evaluates Lispish. Write a [macro](macros.md) there when you need new syntax. With a
[declared shape](macro-shapes.md), a call that's written wrongly is reported as a built-in form's would be. `Source`
can't define, change or give another meaning to a name that Lispish already has.

`Form` adds a [native form](native-forms.md), for syntax that a macro can't express.

## Errors

`BadArgument` shows your refusal under the argument that was written:

```text
error: Type mismatch
  ┌─ input:1:18
  │
1 │ (restock "apple" "three")
  │                  ^^^^^^^ this is a String

The restock function expects this argument to be of this type:

    an Integer

But this argument has this value:

    "three"

Give a whole number, as in (restock "apple" 3).
```

If the argument's type is right and its value isn't, use `EvalException.BadValue`. You give it the message, the title
and the text to show under the argument.

In an async function, check the arguments before the first `await`. A refusal made after it can only point at the
`await`.

For other errors, throw an `EvalException` and set its `Details` to a `Diagnostic`. A mistake in the extension itself,
such as a name that's taken, makes `Use` throw an `InvalidOperationException`.

## State and lifetime

An extension object belongs to one evaluator, so keep state in its fields. Make a new object for each evaluator. Each
evaluator takes one extension of each name.

A program can call your functions from several processes and async tasks at once. Keep what they change in thread-safe
types, such as `ConcurrentDictionary`.

If the class is `IDisposable` or `IAsyncDisposable`, it's disposed with the evaluator. The last one added is disposed
first.

`lispish.Host` calls back into the evaluator. `Call` calls a Lispish function that a program passed to you, and
`CallAsync` calls an async one. `IsFunction` returns `true` for a value that you can call.

`ToLispish` converts a .NET value to a Lispish one. `ToDotNet` converts back, so use it to read a .NET object that a
program passes to you. `Extension<T>()` returns the extension of that type.

A value's `IsTruthy` is `false` only for `false` and `nil`. A condition in Lispish has to be a `BooleanValue`.

## Limits

The `lispish` command loads an extension only from a [package that names it](making-libraries.md#adding-c). Editors don't run
extensions.

[lispish-web](web.md) is built on this API. Its web forms are an extension, `LispishWebExtension`.
