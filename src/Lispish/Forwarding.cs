namespace Lispish;

// Calls that pass their arguments on to a function given as one of them, such as (spawn f argument...), which are
// written with that function's parameters.
internal static class Forwarding
{
    // Which argument is the function, counted from 0, and what is written before it.
    private static readonly Dictionary<string, string[]> Before = new()
    {
        ["spawn"] = [],
        ["spawn-link"] = [],
        ["spawn-monitor"] = [],
        ["child"] = ["id"],
    };

    /// <summary>
    /// The parameters of a call that passes arguments on, once the function is written and the cursor is past it; null
    /// where the call is not such a one, or nothing is known of the function.
    /// </summary>
    public static (string Target, CallSignature Signature)? Of(
        string name, string text, Node call, int cursor, Func<Node, CallSignature?> signatureOf)
    {
        if (!Before.TryGetValue(name, out var before) || call.Children.Count <= before.Length + 1) return null;
        var function = call.Children[before.Length + 1];
        if (function.Kind != NodeKind.Atom || cursor <= function.End || signatureOf(function) is not { } passedOn) return null;
        var target = text[function.Start..function.End];
        return (target, new CallSignature(name, [.. before.Select(w => (Parameter)w), target, .. passedOn.AsWritten]));
    }
}
