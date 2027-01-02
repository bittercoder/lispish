namespace Lispish;

// How a parameter is written, for a cursor in the parameter list of a definition or a fn.
public sealed partial class SignatureHelper
{
    // The line for a list of parameters, or for one (name :type T) in it, or null where the node is neither.
    private static SignatureLine? ParameterLine(string text, Node node, int cursor)
    {
        if (!IsInside(node, cursor)) return null;
        // Inside one parameter's own brackets, its line says enough.
        if (node.IsSequence && IsParameterList(text, node, out _))
            return InAParameter(node, cursor) ? null : WholeList(text, node, cursor);
        if (IsConversion(text, node)) return OneConversion(text, node, cursor);
        return node.Kind == NodeKind.List && node.Parent is { IsSequence: true } list && IsParameterList(text, list, out var head)
            ? OneParameter(text, node, cursor, head, Section(text, list, node.Start))
            : null;
    }

    // The (:type T :converter f) after :accepts, alone or in a vector of them.
    private static bool IsConversion(string text, Node node)
    {
        if (node.Kind != NodeKind.List) return false;
        var written = node.Parent is { IsSequence: true, Parent: { } above } vector && above.Kind == NodeKind.List
            ? vector
            : node;
        if (written.Parent is not { Kind: NodeKind.List, Parent: { IsSequence: true } list } parameter
            || !IsParameterList(text, list, out _))
            return false;
        var before = parameter.Children.TakeWhile(c => c.Start < written.Start).LastOrDefault();
        return before is not null && text[before.Start..before.End] == ":accepts";
    }

    private static SignatureLine OneConversion(string text, Node node, int cursor)
    {
        var converter = node.Children.Any(c => c.End < cursor && text[c.Start..c.End] == ":converter");
        return Bracketed('(', [":type type", ":converter function"], ')', converter ? 1 : 0, node.Start,
            "The function makes a value of the parameter's type from one of this type, as in (fn [s] (System.Double:Parse s)).")
            with { Name = ":accepts" };
    }

    // Past the opening bracket, and not past the closing one, which may not be written yet.
    private static bool IsInside(Node node, int cursor) => cursor > node.Start && (!node.Closed || cursor < node.End);

    private static bool InAParameter(Node list, int cursor) =>
        list.Children.Any(c => c.Kind == NodeKind.List && IsInside(c, cursor));

    private static bool IsParameterList(string text, Node list, out string head)
    {
        head = "";
        // Only a vector: (:meta ...) before the parameters is a list in the same place.
        if (text[list.Start] != '[' || list.Parent is not { Children: [{ Kind: NodeKind.Atom } first, ..] } form) return false;
        head = Evaluator.Unprefixed(text[first.Start..first.End]);
        if (TextDefinition.FunctionParameters(text, form) == list) return true;
        return (DefinitionHeads.IsDefn(head) || head == "defmacro") && TextDefinition.Of(text, form)?.Parameters == list;
    }

    // Which part of a parameter list a place is in: the required ones, or those after &optional, &key or &.
    private static int Section(string text, Node list, int place) =>
        list.Children.LastOrDefault(c => c.Start < place && text[c.Start] == '&') is not { } marker ? 0
            : text[marker.Start..marker.End] switch
            {
                "&optional" => 1,
                "&key" => 2,
                _ => 3
            };

    private static SignatureLine WholeList(string text, Node list, int cursor) =>
        Bracketed('[', ["parameter...", "[&optional parameter...]", "[&key parameter...]", "[& rest]"], ']',
            Section(text, list, cursor), list.Start,
            "A parameter is name, (name :type Type), or a pattern such as [x y]. After &optional and &key, (name default) gives a default.");

    private static SignatureLine OneParameter(string text, Node parameter, int cursor, string head, int section)
    {
        List<string> parts = section switch
        {
            1 => ["name", "[default]", "[:type type]"],
            2 => ["name", "[default]", "[\"description\"]", "[:type type]"],
            _ => ["name", "[:type type]"]
        };
        var before = parameter.Children.TakeWhile(c => c.End < cursor).Count();
        var typed = parameter.Children.Take(before + 1).Any(c => c.Start < cursor && text[c.Start..c.End] == ":type");
        var active = typed || before > 0 && section is 0 or 3 ? parts.Count - 1 : Math.Min(before, parts.Count - 2);
        var hint = section switch
        {
            1 => "The default is used where the argument is left out.",
            2 => "The default is used where the keyword is left out. The description is shown in the doc.",
            _ => head == "defmacro"
                ? "A list without :type takes its argument apart."
                : "A value of another type fails as the function is called. After the type, :strict, :filter, :rejects or :accepts narrow or add to what is taken."
        };
        return Bracketed('(', parts, ')', active, parameter.Start, hint) with { Name = head };
    }

    private static SignatureLine Bracketed(char open, IReadOnlyList<string> parts, char close, int active, int start, string hint)
    {
        var from = 1;
        var ranges = new List<(int, int)>();
        foreach (var part in parts)
        {
            ranges.Add((from, from + part.Length));
            from += part.Length + 1;
        }

        return new SignatureLine($"{open}{string.Join(' ', parts)}{close}", ranges, active) { Hint = hint, Start = start };
    }
}
