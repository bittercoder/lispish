using System.Runtime.CompilerServices;

namespace Lispish;

// A form's items matched against the parts its descriptor gives, with groups and clauses as subtrees. Only what follows
// from the text is here, so a kept tree serves every evaluator. A list among the items has no subtree of its own:
// whether it is a form or a call depends on what its head is bound to when it is looked at.
internal sealed class FormNode
{
    // A list cannot be changed, so what is kept for it stays true.
    private static readonly ConditionalWeakTable<List, FormNode> Analysed = new();

    private FormNode(Evaluator.SpecialForm form, PartNode[] parts) => (Form, Parts) = (form, parts);

    public Evaluator.SpecialForm Form { get; }

    public PartNode[] Parts { get; }

    // For code that is looked at once, such as while macros are expanded, where keeping the tree would cost more than
    // building it again.
    public static FormNode Of(List code, Evaluator.SpecialForm form) =>
        // Evaluators can give one name different descriptors.
        Analysed.TryGetValue(code, out var known) && known.Form == (object)form
            ? known
            : new FormNode(form, Match(code, 1, PartMatcher.ForForm(form.PartsOf(code))));

    // For code that is run, which may be many times.
    public static FormNode Kept(List code, Evaluator.SpecialForm form)
    {
        var node = Of(code, form);
        // A host's descriptor can lead back to its evaluator, which parsed code may outlive.
        if (!form.FromHost) Analysed.AddOrUpdate(code, node);
        return node;
    }

    private static PartNode[] Match(List code, int from, PartMatcher matcher)
    {
        var nodes = new PartNode[Math.Max(code.Count - from, 0)];
        SExprBase? name = null; // one whose binding starts after the next item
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

            nodes[index - 1 - from] = new PartNode(index - 1, item, part, members, part.BoundAfterNext ? null : name);
            name = part.BoundAfterNext ? item : null;
        }

        return nodes;
    }
}

// Index is the item's place in the list it is written in, which is the form or a group of it, and Members is null for
// an item that is neither a group nor a clause. NameBoundAfter is the name before the item that is bound only once the
// item has been evaluated, as in the bindings of let.
internal readonly record struct PartNode(
    int Index, SExprBase Code, FormPart Part, PartNode[]? Members, SExprBase? NameBoundAfter);
