namespace Lispish;

// The (:meta ...) written on a call of a macro goes where the macro puts it, or else on the one thing that the
// expansion defines. Otherwise it is an error, so that it is never dropped without saying so.
public sealed partial class Evaluator
{
    // A macro that takes a fixed number of arguments is not given a clause that would be one too many.
    private static List Arguments(MacroValue macro, List call)
    {
        var arguments = call.Rest;
        var (required, variadic) = PatternArity(macro.Parameters);
        if (variadic || arguments.Count <= required) return arguments;
        var items = arguments.ToArray();
        return items.Any(MetaClause.Is)
            ? new List([.. items.Where(i => !MetaClause.Is(i))]) { Position = arguments.Position }
            : arguments;
    }

    private static SExprBase KeepMetadata(MacroValue macro, List call, SExprBase code)
    {
        List? clause = null;
        foreach (var argument in call.Rest)
            if (MetaClause.Is(argument)) { clause = (List)argument; break; }
        if (clause is null) return code;

        var kept = new HashSet<SExprBase>(ReferenceEqualityComparer.Instance);
        var definitions = new System.Collections.Generic.List<List>();
        Look(code, inDefinition: false);
        var dropped = clause.Rest.ToArray().Where(e => !kept.Contains(e)).ToList();
        if (dropped.Count == 0) return code;

        if (definitions is not [var only])
            throw MetaProblem(
                $"{macro.Name}: its expansion defines {(definitions.Count == 0 ? "nothing" : "several things")}, so (:meta ...) has nowhere to go",
                clause.Position.IsKnown ? clause.Position : call.Position, "Metadata would be dropped",
                definitions.Count == 0 ? $"{macro.Name} defines nothing to put this on" : $"{macro.Name} defines several things",
                definitions.Count == 0
                    ? "Remove the clause, or write it on a definition."
                    : $"The macro has to say which, by writing (:meta ...) in the code that it returns.");

        return Put(code, only, new List([new KeywordValue("meta"), .. dropped]) { Position = clause.Position });

        void Look(SExprBase form, bool inDefinition)
        {
            if (form is not List list || list.IsEmpty || list.First is Symbol { Name: "quote" }) return;
            if (MetaClause.Is(list))
            {
                foreach (var entry in list.Rest) kept.Add(entry);
                return;
            }

            var defines = list is { Count: >= 3, First: Symbol head } && IsDefiningHead(Unprefixed(head.Name));
            if (defines && !inDefinition) definitions.Add(list);
            foreach (var inner in list) Look(inner, inDefinition || defines);
        }
    }

    private static bool IsDefiningHead(string head) =>
        DefinitionHeads.IsDefn(head) || head is "def" or "defmacro" or "defrecord" or "defunion" or "defenum" or "defclass" or "definterface" or "defendpoints";

    // The code with the clause written in one of its definitions, after the name and any doc.
    private static SExprBase Put(SExprBase form, List definition, List clause)
    {
        if (ReferenceEquals(form, definition))
        {
            var items = definition.ToArray();
            var at = items.Length > 3 && items[2] is StringValue ? 3 : 2;
            for (var i = at; i < items.Length; i++)
                if (MetaClause.Is(items[i]))
                {
                    items[i] = new List([.. ((List)items[i]).ToArray(), .. clause.Rest.ToArray()]) { Position = clause.Position };
                    return new List(items) { Position = definition.Position };
                }

            return new List([.. items[..at], clause, .. items[at..]]) { Position = definition.Position };
        }

        if (form is not List { IsEmpty: false } list) return form;
        var parts = list.ToArray();
        var changed = false;
        for (var i = 0; i < parts.Length; i++)
        {
            var put = Put(parts[i], definition, clause);
            changed |= !ReferenceEquals(put, parts[i]);
            parts[i] = put;
        }

        return changed ? new List(parts) { Position = list.Position } : list;
    }
}
