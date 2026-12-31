using Lispish.LanguageServer;

namespace Lispish;

public sealed partial class Completer
{
    // Where the key of an entry of (:meta ...) is written, the keys that fit what the clause is on are offered.
    private Completions? MetaKeyCompletions(string text, int start, int cursor)
    {
        var chain = CompletionScope.Around(Syntax.Of(text), cursor);
        if (chain is not [.., var clause, var entry] || Head(clause) != ":meta"
            || entry.Children.Any(c => c.Start < start && c.End <= start))
            return null;

        var keys = MetaKeys(text);

        var target = Target(chain);
        return Matching(start, text[start..cursor],
            keys.Where(k => k.Value.Targets.Contains(target)).Select(k => k.Key).Order(StringComparer.Ordinal),
            name => keys[name].Doc, _ => "function") with { Exclusive = true };

        string Head(Node list) => list.Children is [var first, ..] ? text[first.Start..first.End] : "";

        // What the clause is written on: the form that holds it, or a part of that form.
        string Target(List<Node> lists)
        {
            var holder = lists.Count > 2 ? lists[^3] : null;
            var outer = lists.Count > 3 ? lists[^4] : null;
            var written = Evaluator.Unprefixed(holder is null ? "" : Head(holder));
            return Evaluator.MetaTargetOf(written) ?? written switch
            {
                "property" or "event" or "field" => "field",
                "method" or "static" or "constructor" or "get" or "post" or "put" or "delete" or "patch" => "function",
                var head when head.StartsWith(':') && outer is not null && Head(outer) == "defenum" => "enum-value",
                _ when holder?.Parent is { } within && Head(within) == "defrecord" => "field",
                _ => "parameter"
            };
        }
    }

    // The keys there are: the built-in ones, those the session has declared and those the text declares.
    private Dictionary<string, (string[] Targets, string? Doc)> MetaKeys(string text)
    {
        var keys = evaluator.BuiltInMetaKeys.Values.ToDictionary(
            k => k.Name, k => (Targets: k.Targets.ToArray(), k.Doc), StringComparer.Ordinal);
        foreach (var key in evaluator.GlobalMetaKeys()) keys[key.Name] = ([.. key.Targets], key.Doc);
        foreach (var node in Syntax.Of(text).Top)
        {
            if (Head(node) != "defmeta") continue;
            try
            {
                if (Parser.ParseAll(text[node.Start..node.End]) is not [List form]) continue;
                var (name, doc, _, targets, _) = Evaluator.ReadDefmeta(form);
                keys[name.Name] = ([.. targets], doc);
            }
            catch (Exception e) when (e is EvalException or ParseException)
            {
                // A key that is half written is not offered yet.
            }
        }

        return keys;

        string Head(Node list) => list.Children is [var first, ..] ? text[first.Start..first.End] : "";
    }
}
