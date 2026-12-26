// The example of site/extensions.md, which a test holds to be what the page shows.
using System.Collections.Concurrent;
using Lispish;

namespace Lispish.Extension.Tests;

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
