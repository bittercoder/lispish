namespace Lispish;

/// <summary>
/// What a form defines by name. define goes by its shape, and defpattern and defunion are macros, so those are told by
/// their heads; any other form says it in its parts, with <see cref="FormPart.Defines"/>.
/// </summary>
internal static class Defining
{
    private static DefinitionKind? ByHead(string head, bool makesFunction) => head switch
    {
        "define" or "define-async" => makesFunction ? DefinitionKind.Function : DefinitionKind.Value,
        "defpattern" => DefinitionKind.Generic,
        "defunion" => DefinitionKind.Interface,
        _ => null
    };

    private static bool IsLambda(string head) => head is "lambda" or "fn" or "async-lambda";

    /// <summary>What a parsed form defines, or null. The name may be something else, where the form is written wrongly.</summary>
    public static (SExprBase Name, DefinitionKind Kind)? In(List form, FormRegistry forms)
    {
        if (form is not { Count: >= 2, First: Symbol { Package: null } head }) return null;
        var second = form.ElementAt(1);
        var makesFunction = second is List
            || form.Count > 2 && form.ElementAt(2) is List { IsEmpty: false, First: Symbol lambda } && IsLambda(lambda.Name);
        if (ByHead(head.Name, makesFunction) is { } kind) return (second is List { Count: > 0 } list ? list.First : second, kind);
        if (forms.Find(head)?.Described is not { } shape) return null;
        var matcher = PartMatcher.ForForm(shape.PartsFor(second is List));
        foreach (var item in form.Rest)
            if (matcher.Next(item).Defined is { } defined)
                return (item, defined);
        return null;
    }

    /// <summary>The same, for a form of text that may not parse. The name is always an atom.</summary>
    public static (Node Name, DefinitionKind Kind)? In(string text, Node form, FormRegistry forms)
    {
        if (form is not { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } head, var second, ..] }) return null;
        string Word(Node node) => text[node.Start..node.End];
        var makesFunction = second.Kind == NodeKind.List
            || form.Children is [_, _, { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } lambda, ..] }, ..]
            && IsLambda(Word(lambda));
        if (ByHead(Word(head), makesFunction) is { } kind)
        {
            var named = second.Kind == NodeKind.List ? second.Children.FirstOrDefault() : second;
            return named is { Kind: NodeKind.Atom } ? (named, kind) : null;
        }

        if (forms.Find(Word(head))?.Described is not { } shape) return null;
        var matcher = PartMatcher.ForForm(shape.PartsFor(second.Kind == NodeKind.List));
        foreach (var item in form.Children.Skip(1))
            if (matcher.NextOf(text, item).Defined is { } defined)
                return item.Kind == NodeKind.Atom ? (item, defined) : null;
        return null;
    }

    /// <summary>The names that a text defines at its top level.</summary>
    public static HashSet<string> Names(string text, Syntax syntax, FormRegistry forms)
    {
        var names = new HashSet<string>();
        foreach (var form in syntax.Top)
            if (In(text, form, forms) is var (name, _))
                names.Add(text[name.Start..name.End]);
        return names;
    }
}
