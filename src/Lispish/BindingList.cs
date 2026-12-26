using System.Runtime.CompilerServices;

namespace Lispish;

// A form that binds names is written with a vector or a list of them, and works from the list this gives for either.
internal static class BindingList
{
    // By the vector, so that a form that is run again and again has its list made once.
    private static readonly ConditionalWeakTable<VectorValue, List> OfVectors = [];

    /// <summary>The list, or the list that a vector stands for, or null for anything else.</summary>
    public static List? Of(SExprBase? code) => code switch
    {
        List list => list,
        VectorValue vector => OfVectors.GetValue(vector, Make),
        _ => null
    };

    // The same for a pattern, whose lists and vectors may take apart an argument, so are made into lists all the way in.
    public static SExprBase Deep(SExprBase code)
    {
        if (code is not (List or VectorValue)) return code;

        var written = Of(code)!;
        var items = written.ToArray();
        var changed = false;
        for (var i = 0; i < items.Length; i++)
        {
            var item = Deep(items[i]);
            changed |= !ReferenceEquals(item, items[i]);
            items[i] = item;
        }

        return changed ? Build(items, written.Position) : written;
    }

    private static List Make(VectorValue vector) => Build(vector.Items.AsSpan(), vector.Position);

    private static List Build(ReadOnlySpan<SExprBase> items, SourcePosition position)
    {
        var list = List.Empty;
        for (var i = items.Length - 1; i > 0; i--) list = List.Cons(items[i], list);
        return items.IsEmpty ? List.Empty : List.Cons(items[0], list, position);
    }
}
