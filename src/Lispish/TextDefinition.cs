using Lispish.LanguageServer;

namespace Lispish;

// The name and parameters of a function or macro, as the text of its definition writes them.
internal static class TextDefinition
{
    // The first Skip children of Parameters are not parameters: (define (name a) ...) starts them with the name.
    public readonly record struct Found(Node Name, Node Parameters, int Skip);

    public static Found? Of(string text, Node form)
    {
        if (form.Children is not [{ Kind: NodeKind.Atom } head, var second, ..]) return null;
        switch (Word(text, head))
        {
            case var word when DefinitionHeads.IsDefine(word) && word != "def" && second.Kind == NodeKind.List:
                return second.Children is [{ Kind: NodeKind.Atom } named, ..] ? new Found(named, second, 1) : null;
            case var word when DefinitionHeads.IsDefine(word) && second.Kind == NodeKind.Atom:
                return form.Children.Count > 2 && FunctionParameters(text, form.Children[2]) is { } written
                    ? new Found(second, written, 0)
                    : null;
            case var word when DefinitionHeads.IsDefn(word) && second.Kind == NodeKind.Atom:
                var at = form.Children.Count > 3 && form.Children[2].Kind == NodeKind.String ? 3 : 2;
                return form.Children.Count > at && form.Children[at].Kind == NodeKind.List
                    ? new Found(second, form.Children[at], 0)
                    : null;
            case "defmacro" or "defpattern" or "defrecord" or "defgeneric" when second.Kind == NodeKind.Atom:
                return form.Children.Count > 2 && form.Children[2].Kind == NodeKind.List
                    ? new Found(second, form.Children[2], 0)
                    : null;
            default:
                return null;
        }
    }

    // The parameter list of (lambda (a) ...), (fn [a] ...) and their async forms, or null.
    public static Node? FunctionParameters(string text, Node function) =>
        function.Children is [{ Kind: NodeKind.Atom } head, { Kind: NodeKind.List } parameters, ..]
        && Word(text, head) is var word && (word == "=>" || DefinitionHeads.IsLambda(word))
            ? parameters
            : null;

    private static string Word(string text, Node node) => Evaluator.Unprefixed(text[node.Start..node.End]);
}
