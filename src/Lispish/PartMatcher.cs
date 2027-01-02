namespace Lispish;

/// <summary>
/// Says which part of a form each item written in it is, taking them one after another. Macro expansion and what makes
/// await work both go by this, so they agree on what is code.
/// </summary>
internal struct PartMatcher(IReadOnlyList<FormPart>? parts, bool startsAgain)
{
    // A form that says nothing of its parts is taken to be code all through, as is one it has not been told of.
    private static readonly FormPart Undescribed = new("part") { Repeats = true };

    // What is written beyond the parts, and a keyword that an option is written after.
    public static readonly FormPart Beyond = new("data") { Role = PartRole.Data };

    public static PartMatcher ForForm(IReadOnlyList<FormPart>? parts) => new(parts, startsAgain: false);

    // For a list written where a group or a clause goes, and the first of its items to be matched: the word that a
    // clause starts with is not one of its parts.
    public static (PartMatcher Matcher, int From) ForGroup(FormPart group) =>
        group.Placement == PartPlacement.Clause
            ? (new PartMatcher(group.Parts, startsAgain: false), 1)
            : (new PartMatcher(group.Parts, group.StartsAgain), 0);

    private int _next; // the next positional part
    private FormPart? _option; // what the keyword just met says follows it

    /// <summary>The option whose keyword was the item just matched, so that what comes next is for it.</summary>
    public FormPart? Option => _option;

    public FormPart Next(SExprBase item)
    {
        if (parts is null) return Undescribed;
        if (_option is { } option)
        {
            _option = null;
            return option;
        }

        if (item is KeywordValue keyword)
        {
            // By place, as going through the list with foreach would allocate each time.
            for (var i = 0; i < parts.Count; i++)
                if (parts[i].Placement == PartPlacement.Option && Spells(parts[i].Name, keyword))
                {
                    _option = parts[i];
                    return Beyond;
                }
        }
        else if (item is List { IsEmpty: false } list && list.First is Symbol or KeywordValue)
        {
            for (var i = 0; i < parts.Count; i++)
                if (parts[i].Placement == PartPlacement.Clause && Starts(list.First, parts[i].Name))
                    return parts[i];
        }

        return NextByPlace(item is StringValue, item is KeywordValue);
    }

    /// <summary>The same, for an item of text that may not parse.</summary>
    public FormPart NextOf(string text, Node item) => Next(
        item.Kind == NodeKind.Atom && text[item.Start] == ':' ? text[item.Start..item.End] : null,
        item is { Head: { } first } ? text[first.Start..first.End] : null,
        item.Kind == NodeKind.String);

    /// <summary>
    /// The same, for what is read from text that may not parse: an atom as it is written, or else the word that a list
    /// starts with, or neither.
    /// </summary>
    public FormPart Next(string? atom, string? head, bool isString = false)
    {
        if (parts is null) return Undescribed;
        if (_option is { } option)
        {
            _option = null;
            return option;
        }

        foreach (var part in parts)
            if (part.Placement == PartPlacement.Option && part.Name == atom)
            {
                _option = part;
                return Beyond;
            }
            else if (part.Placement == PartPlacement.Clause && part.Name == head)
                return part;

        return NextByPlace(isString, atom?.StartsWith(':') == true);
    }

    private FormPart NextByPlace(bool isString, bool isKeyword)
    {
        if (parts is null) return Undescribed;
        while (_next < parts.Count && !parts[_next].Positional) _next++;
        if (_next == parts.Count)
        {
            if (!startsAgain) return Beyond;
            _next = 0;
            while (_next < parts.Count && !parts[_next].Positional) _next++;
            if (_next == parts.Count) return Beyond;
        }

        var found = parts[_next];
        if (found.Special == PartSpecial.Docstring && !isString || found.Special == PartSpecial.Flag && !isKeyword)
        {
            _next++;
            return NextByPlace(isString, isKeyword);
        }

        if (!found.Repeats) _next++;
        return found;
    }

    private static bool Starts(SExprBase first, string head) => first switch
    {
        Symbol symbol => symbol.Name == head,
        KeywordValue keyword => Spells(head, keyword),
        _ => false
    };

    // Whether it is the keyword written, with its colon.
    private static bool Spells(string name, KeywordValue keyword) =>
        name.Length == keyword.Name.Length + 1 && name[0] == ':' && name.EndsWith(keyword.Name, StringComparison.Ordinal);
}
