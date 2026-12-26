namespace Lispish;

// The items of a form, or of a group or clause in one, each with the part of it that it is. Macro expansion and the
// search for an await both read a form through this, so that they agree. It allocates nothing.
internal struct PartWalk
{
    private PartMatcher _matcher;
    private List _rest;
    private int _index;

    private PartWalk(List code, int from, PartMatcher matcher)
    {
        (_matcher, _rest) = (matcher, code);
        for (; _index < from && !_rest.IsEmpty; _index++) _rest = _rest.Rest;
    }

    public static PartWalk Of(List form, Evaluator.SpecialForm descriptor) =>
        new(form, 1, PartMatcher.ForForm(descriptor.PartsOf(form)));

    public static PartWalk OfGroup(List group, FormPart part)
    {
        var (matcher, from) = PartMatcher.ForGroup(part);
        return new PartWalk(group, from, matcher);
    }

    public PartItem Current { get; private set; }

    public readonly PartWalk GetEnumerator() => this;

    // A name that is bound only after the next item, as in the bindings of let, is not given by itself but with that item.
    public bool MoveNext()
    {
        SExprBase? name = null;
        while (!_rest.IsEmpty)
        {
            var code = _rest.First;
            var index = _index++;
            _rest = _rest.Rest;
            var part = _matcher.Next(code);
            if (part.BoundAfterNext)
            {
                name = code;
                continue;
            }

            Current = new PartItem(index, code, part, name);
            return true;
        }

        return false;
    }
}

// Index is the item's place in the list it is written in, which is the form or a group of it.
internal readonly record struct PartItem(int Index, SExprBase Code, FormPart Part, SExprBase? NameBoundAfter)
{
    public bool TryGroup(out PartWalk members)
    {
        var group = Part.Parts is null ? null : Code as List;
        members = group is { IsEmpty: false } ? PartWalk.OfGroup(group, Part) : default;
        return group is { IsEmpty: false };
    }
}
