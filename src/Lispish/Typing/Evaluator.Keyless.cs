using System.Collections;
using System.Runtime.CompilerServices;

namespace Lispish;

public sealed partial class Evaluator
{
    // The error of get on what has no keys and is not read by index, which always fails when it runs; or null.
    private static EvalException? GetByPosition(List call, TypeExpr type)
    {
        var target = call[1];
        bool? isSet = TypeSubstitution.WithoutNil(type) switch
        {
            NamedType { Name: "List" or "LazySeq" or "Array" } => false,
            // A name of Lispish's is not looked for in .NET, which would load the whole framework to miss it.
            NamedType { Arguments.Count: 0, Name: var name }
                when !BuiltInType.All.ContainsKey(name) && DotNet.TryFindType(name, out var found) => KeylessSet(found),
            _ => null
        };
        if (isSet is not { } set) return null;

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
                Fixes = !set && call[2] is IntValue && call.First is Symbol head
                    ? FixEdits.Renames(head.Position, head.Name, ["nth"])
                    : []
            }
        };
    }

    // Weak, so that it does not keep a program's type loaded.
    private static readonly ConditionalWeakTable<Type, StrongBox<bool?>> Keyless = new();

    // False for a .NET list or array and true for a set, where it is not read by key as well; otherwise null. Both get
    // and the check of a call of it ask this.
    private static bool? KeylessSet(Type type) => Keyless.GetValue(type, static type =>
    {
        var all = type.GetInterfaces().Prepend(type).ToList();
        bool Has(string method) => all.Any(t => t.GetMethods().Any(m => m.Name == method));
        if (all.Contains(typeof(IDictionary)) || Has("ContainsKey")) return new(null);
        if (all.Contains(typeof(IList))) return new(false);
        // A set need not be an ISet<>, as an IReadOnlySet<> is not.
        return new(Has("IsSubsetOf") ? true : null);
    }).Value;
}
