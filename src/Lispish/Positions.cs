namespace Lispish;

internal static class Positions
{
    /// <summary>The same code, with each position changed.</summary>
    public static SExprBase MapPositions(this SExprBase code, Func<SourcePosition, SourcePosition> map)
    {
        if (code is AtomBase atom) return atom with { Position = map(atom.Position) };
        if (code is not List list) return code;
        if (list.IsEmpty) return new List { Position = map(list.Position) };

        var items = list.Select(item => item.MapPositions(map)).ToArray();
        var result = List.Empty;
        for (var i = items.Length - 1; i > 0; i--) result = List.Cons(items[i], result);
        return List.Cons(items[0], result, map(list.Position));
    }
}
