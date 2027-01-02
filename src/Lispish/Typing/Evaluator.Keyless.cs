using System.Collections;

namespace Lispish;

public sealed partial class Evaluator
{
    // The error of get on what has no keys and is not read by index, which always fails when it runs; or null.
    private static EvalException? GetByPosition(List call, TypeExpr type)
    {
        var target = call[1];
        var (ordered, set) = TypeSubstitution.WithoutNil(type) switch
        {
            NamedType { Name: "List" or "LazySeq" or "Array" } => (true, false),
            NamedType { Arguments.Count: 0, Name: var name } when DotNet.TryFindType(name, out var found) => Keyless(found),
            _ => (false, false)
        };
        if (!ordered && !set) return null;

        var written = Unify.Show(TypeSubstitution.WithoutNil(type));
        var message = $"get: {written} has no keys";
        var at = target.Position.IsKnown ? target.Position : call.Position;
        return new EvalException(message, at)
        {
            Explain = _ => new Diagnostic("Nothing to get by key")
            {
                Primary = new Label(default, $"this is {Inference.Article(written)}"),
                Text = "get reads a dictionary or a set by key, and a vector or a string by index.",
                Hint = set
                    ? "To ask whether a .NET set holds an item, use has?."
                    : "To read an item by its position, use nth.",
                Fixes = ordered && call[2] is IntValue && call.First is Symbol head
                    ? FixEdits.Renames(head.Position, head.Name, ["nth"])
                    : []
            }
        };
    }

    // A .NET list or array, or a set, that is not read by key as well.
    private static (bool Ordered, bool Set) Keyless(Type type)
    {
        var all = type.GetInterfaces().Prepend(type).ToList();
        if (all.Any(t => t == typeof(IDictionary) || t.GetMethod("ContainsKey") is not null)) return (false, false);
        bool Is(Type definition) => all.Any(t => t.IsGenericType && t.GetGenericTypeDefinition() == definition);
        return all.Contains(typeof(IList)) || Is(typeof(IList<>)) ? (true, false) : (false, Is(typeof(ISet<>)));
    }
}
