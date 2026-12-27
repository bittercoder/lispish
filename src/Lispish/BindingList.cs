using System.Runtime.CompilerServices;

namespace Lispish;

// A form that binds names is written with a vector of them, and works from the list this gives for it. Code that keeps
// the old forms, or was built rather than written, may give a list.
internal static class BindingList
{
    // By the vector, so that a form that is run again and again has its list made once.
    private static readonly ConditionalWeakTable<VectorValue, List> OfVectors = [];

    /// <summary>
    /// What a form that binds names was given: the list that a vector stands for, or null. This is for where the form
    /// is binding. What only reads code uses <see cref="Items"/>.
    /// </summary>
    /// <param name="form">What the form is called, for the error.</param>
    /// <exception cref="EvalException">A list was written there, rather than built by code.</exception>
    public static List? Of(SExprBase? code, string? form = null) =>
        code is List list && OldForms.AreRefused(list.Position) ? throw OldForms.ListOfNames(list, form) : Items(code);

    /// <summary>The items of a list or a vector as a list, or null for anything else.</summary>
    public static List? Items(SExprBase? code) => code switch
    {
        List list => list,
        VectorValue vector => OfVectors.GetValue(vector, Make),
        _ => null
    };

    // A vector of the items of a list, which is kept as what the vector stands for.
    public static VectorValue Vector(List items, SourcePosition at)
    {
        var vector = VectorValue.Of(items) with { Position = at };
        OfVectors.Add(vector, items);
        return vector;
    }

    // The items of a part that is made of parts, which may be written as a vector where it binds names.
    public static List? Group(FormPart part, SExprBase code) =>
        part.Parts is null ? null : part.IsBindingList ? Items(code) : code as List;

    // The same where the form is binding.
    public static List? BoundGroup(FormPart part, SExprBase code, string form) =>
        part.IsVector ? Of(code, form) : part.IsBindingList ? Items(code) : code as List;

    // The same for a pattern, whose lists and vectors may take apart an argument, so are made into lists all the way in.
    public static SExprBase Deep(SExprBase code)
    {
        if (Items(code) is not { } written) return code;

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

    // A macro's parameters, or a group within them, as code to suggest. Every list there takes an argument apart, so it
    // is written as a vector.
    public static string SuggestedPattern(SExprBase pattern) => pattern is List list
        ? $"[{string.Join(' ', list.Select(SuggestedPattern))}]"
        : pattern.ToSyntax();

    public static List Build(ReadOnlySpan<SExprBase> items, SourcePosition position)
    {
        var list = List.Empty;
        for (var i = items.Length - 1; i > 0; i--) list = List.Cons(items[i], list);
        return items.IsEmpty ? new List { Position = position } : List.Cons(items[0], list, position);
    }

    private static List Make(VectorValue vector) => Build(vector.Items.AsSpan(), vector.Position);
}
