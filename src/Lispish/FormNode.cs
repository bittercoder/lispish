using System.Runtime.CompilerServices;

namespace Lispish;

// A form's items matched against the parts its descriptor gives, with groups and clauses as subtrees. Only what follows
// from the text is here, so the tree is built once and shared by every evaluator. A list among the items has no subtree
// of its own: whether it is a form or a call depends on what its head is bound to when it is looked at.
internal sealed class FormNode
{
    // A list cannot be changed, so what is kept for it stays true.
    private static readonly ConditionalWeakTable<List, FormNode> Analysed = new();

    private FormNode(Evaluator.SpecialForm form, PartNode[] parts) => (Form, Parts) = (form, parts);

    public Evaluator.SpecialForm Form { get; }

    /// <summary>The items after the form's name.</summary>
    public PartNode[] Parts { get; }

    public static FormNode Of(List code, Evaluator.SpecialForm form)
    {
        // Evaluators can give one name different descriptors.
        if (Analysed.TryGetValue(code, out var known) && known.Form == (object)form) return known;

        var node = new FormNode(form, Match(code, 1, PartMatcher.ForForm(form.PartsOf(code))));
        // A host's descriptor can lead back to its evaluator, which parsed code may outlive.
        if (!form.FromHost) Analysed.AddOrUpdate(code, node);
        return node;
    }

    private static PartNode[] Match(List code, int from, PartMatcher matcher)
    {
        var nodes = new PartNode[Math.Max(code.Count - from, 0)];
        PartNode? name = null; // one whose binding starts after the next item
        var index = 0;
        foreach (var item in code)
        {
            if (index++ < from) continue;
            var part = matcher.Next(item);
            PartNode[]? members = null;
            if (part.Parts is not null && item is List { IsEmpty: false } group)
            {
                var (inner, first) = PartMatcher.ForGroup(part);
                members = Match(group, first, inner);
            }

            var node = new PartNode(index - 1, item, part, members, part.BoundAfterNext ? null : name);
            nodes[index - 1 - from] = node;
            name = part.BoundAfterNext ? node : null;
        }

        return nodes;
    }
}

/// <summary>One item written in a form.</summary>
/// <param name="Index">Where it is in the list it is written in, which is the form or a group of it.</param>
/// <param name="Members">The items of a group or a clause, or null if it is not one.</param>
/// <param name="NameBoundAfter">The name written before it that is bound only once it has been evaluated.</param>
internal sealed record PartNode(int Index, SExprBase Code, FormPart Part, PartNode[]? Members, PartNode? NameBoundAfter);
