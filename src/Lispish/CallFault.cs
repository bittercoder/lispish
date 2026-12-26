using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Lispish;

/// <summary>A step into what was written: to the key of that name in a map, rather than to its value.</summary>
internal sealed record MapKey(string Name);

/// <summary>
/// A place in a program's call of a built-in module's function: what was written for an argument, or after an option,
/// or a part of that. A step of the path is the place of an item in a vector or a list, the name of a key whose value is
/// meant, or a <see cref="MapKey"/>.
/// </summary>
internal readonly record struct Spot(int Argument, string? Option, object[] Path)
{
    public bool IsCall => Argument < 0 && Option is null;

    public static Spot Call => new(-1, null, []);

    public static Spot Arg(int argument, params object[] path) => new(argument, null, path);

    public static Spot Named(string option, params object[] path) => new(-1, option, path);

    /// <summary>The expression for this in a call, or as near to it as was written, or null if none of it was.</summary>
    public SExprBase? Find(List? call)
    {
        if (call is null) return null;
        SExprBase? found = null;
        if (Option is null)
        {
            if (Argument >= 0 && Argument + 1 < call.Count) found = call[Argument + 1];
        }
        else
        {
            for (var i = 1; i + 1 < call.Count; i++)
                if (call[i] is KeywordValue { Name: var name } && name == Option)
                    found = call[i + 1];
        }

        if (found is not { Position.IsKnown: true }) return null;
        foreach (var step in Path)
        {
            if (Into(found, step) is not { Position.IsKnown: true } inner) break;
            found = inner;
        }

        return found;
    }

    private static SExprBase? Into(SExprBase written, object step) => (written, step) switch
    {
        (VectorValue vector, int i) => i < vector.Count ? vector.Items[i] : null,
        // A vector or a list may be written as a call that makes it, or quoted.
        (List { First: Symbol { Name: "list" or "vector" } } list, int i) => i + 1 < list.Count ? list[i + 1] : null,
        (List { Count: 2, First: Symbol { Name: "quote" } } quoted, _) => Into(quoted[1], step),
        (List list, int i) => i < list.Count ? list[i] : null,
        (MapValue map, string key) => map.Items.FirstOrDefault(e => Named(e.Key, key)).Value,
        (MapValue map, MapKey key) => map.Items.Keys.FirstOrDefault(k => Named(k, key.Name)),
        _ => null
    };

    private static bool Named(SExprBase key, string name) =>
        key is KeywordValue keyword && keyword.Name == name || key is StringValue text && text.Value == name;
}

/// <summary>
/// What a function of a built-in module says is wrong with a call of it, before what was written there is known. The
/// call is found once the error is out of the module (see <see cref="EvalException.Located"/>).
/// </summary>
internal sealed partial record CallFault(Spot At, string Title, string Label) : PendingFault
{
    private const int MaxCorrection = 80; // characters of a corrected call that is worth showing

    /// <summary>What to do.</summary>
    public string? Hint { get; init; }

    /// <summary>What to do, with the program's own code rewritten. Where it gives null, <see cref="Hint"/> is said.</summary>
    public Func<List, string?>? Corrected { get; init; }

    /// <summary>Edits of the call that would put it right.</summary>
    public Func<List, IReadOnlyList<Fix>>? Fixes { get; init; }

    /// <summary>The other places that are part of it.</summary>
    public ImmutableArray<(Spot At, string Text)> Also { get; init; } = [];

    /// <summary>A name that was written, and those that may have been meant by it, to offer in its place.</summary>
    public (string Written, IReadOnlyList<string> Meant)? Rename { get; init; }

    /// <summary>What more there is to say, as when an error came from a function that the program gave.</summary>
    public Diagnostic? Whole { get; init; }

    /// <summary>The diagnostic, apart from where its primary label is, which is the error's own position.</summary>
    public Diagnostic Explain(string message, List? call)
    {
        var primary = At.Find(call)?.Position ?? default;
        // Where the part at fault was not written, as through apply, a label about that part would be about the call.
        var label = primary.IsKnown || At.IsCall ? Label : "in this call";
        return (Whole ?? new Diagnostic(Title)) with
        {
            Title = Title,
            Primary = new Label(default, label),
            Secondary = [.. Whole?.Secondary ?? [], .. Also.Select(a => new Label(a.At.Find(call)?.Position ?? default, a.Text))
                .Where(l => l.At.IsKnown && l.At != primary)],
            Text = message,
            Fixes = call is not null && Fixes is not null ? Fixes(call)
                : Rename is var (written, meant) && primary.IsKnown ? FixEdits.Renames(primary, written, meant)
                : Whole?.Fixes ?? [],
            Hint = (call is null ? null : Corrected?.Invoke(call)) ?? Hint
        };
    }

    /// <summary>
    /// The call with an argument written another way, or with more put after its last, on a line of its own to be shown
    /// under a sentence; or null if that is too long to be worth showing.
    /// </summary>
    public static string? Rewrite(string sentence, List call, int argument, string? code)
    {
        var items = call.Select(Blame.Shown).ToList();
        // A call that a macro made is not what was written, and has names that are no one's to type.
        if (items.Any(item => InternalName().IsMatch(item))) return null;
        if (argument + 1 >= items.Count) items.Add(code!);
        else if (code is null) items.RemoveAt(argument + 1);
        else items[argument + 1] = code;
        var corrected = $"({string.Join(' ', items)})";
        return corrected.Length > MaxCorrection ? null : $"{sentence}\n\n    {corrected}";
    }

    [GeneratedRegex(@"(?<![\w~%])%[a-zA-Z]")]
    private static partial Regex InternalName();
}
