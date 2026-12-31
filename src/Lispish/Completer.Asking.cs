namespace Lispish;

public sealed partial class Completer
{
    // The names, metadata keys and modules that the forms which ask about definitions are given.
    private Completions? AskedCompletions(string text, int start, int cursor)
    {
        var typed = text[start..cursor];
        // An alias, a .NET type and a member are completed as they are anywhere.
        if (typed.AsSpan().IndexOfAny('/', ':', '.') >= 0) return null;
        var syntax = Syntax.Of(text);
        if (CompletionScope.Around(syntax, cursor) is not [.., { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } head, ..] } form])
            return null;
        var before = form.Children.Where(c => c.End <= start && c.Start < start && c != head).ToList();
        var word = Evaluator.Unprefixed(text[head.Start..head.End]);
        if (start <= head.End) return null;

        var last = before.Count > 0 ? text[before[^1].Start..before[^1].End] : "";
        if (word == "meta-of" && before.Count == 1 || word == "names" && last == ":meta")
        {
            var keys = MetaKeys(text);
            return Matching(start, typed, keys.Keys.Order(StringComparer.Ordinal), name => keys[name].Doc, _ => "function")
                with { Exclusive = true };
        }

        if (word is "unknowns" or "strict-check" && before.Count == 0)
        {
            var modules = evaluator.LoadedModuleNames().Concat(syntax.Top
                .Where(n => n.Children is [var first, _, ..] && text[first.Start..first.End] == "module")
                .Select(n => text[n.Children[1].Start..n.Children[1].End]));
            return Matching(start, typed, modules, kind: _ => "namespace") with { Exclusive = true };
        }

        if (before.Count != 0 || word is not ("doc" or "signature" or "effect-of" or "meta" or "meta-of"))
            return null;

        var written = Written(text, syntax, start, Forms);
        var names = evaluator.GlobalNames().Where(n => !n.StartsWith('%') && !evaluator.IsRemovedName(n)).Concat(written.Keys);
        if (word is "doc" or "meta" or "meta-of")
            names = names.Concat(evaluator.TypeNamesInScope().Select(t => t.Name)).Concat(evaluator.UnionNames());
        if (word == "doc") names = names.Concat(MetaKeys(text).Keys);
        string? Kind(string name) => written.TryGetValue(name, out var line) ? line.Kind
            : evaluator.KindOf(name);
        // What cannot match is dropped before anything is asked of it.
        names = names.Where(n => n.StartsWith(typed, StringComparison.OrdinalIgnoreCase));
        // A form's effect is not asked for.
        if (word == "effect-of") names = names.Where(n => Kind(n) is "function" or "generic");
        return Matching(start, typed, names, name => written.TryGetValue(name, out var line) ? line.Detail : Describe(name), Kind,
            // What the program defines comes before what the language has.
            name => written.ContainsKey(name) ? 0 : 1) with { Exclusive = true };
    }
}
