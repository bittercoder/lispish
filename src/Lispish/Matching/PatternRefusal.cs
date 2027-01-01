namespace Lispish;

// What is wrong with a list in a pattern that is neither a record nor a pattern of match's own, so that it has to be a
// type's, as in (String s) or (Exception e :Message m). match refuses it when it runs, and check before that.
internal static class PatternRefusal
{
    // Null where the list is a type pattern. The list is as it was written.
    public static (string Label, string Message, string Hint)? Of(List written)
    {
        if (written is { IsEmpty: false, First: KeywordValue first })
        {
            var list = new List([new Symbol("list"), .. written]).ToSyntax();
            return ("a list in a pattern starts with list",
                $"a list is matched with {list}, got {written.ToSyntax()}",
                $"To match a list that starts with {first.ToSyntax()}, write {list}.");
        }

        if (written is { IsEmpty: false, First: Symbol } && written.Count % 2 == 0
            && written.Rest.Where((_, i) => i % 2 == 1).All(p => p is KeywordValue))
            return null;

        return ($"{written.ToSyntax()} is not a pattern",
            $"match: a type pattern is (Type name), got {written.ToSyntax()}",
            "A type pattern is a type and one name, such as (String s).");
    }
}
