namespace Lispish;

// #(body) reads as (lisp/fn [argument...] (body)), where lisp/fn is the fn that nothing a program defines can replace.
// The arguments keep the names they are written with, such as % %2 and %&.
internal static class ReaderFunction
{
    public const string Head = "lisp/fn";

    public const int MostArguments = 20;

    /// <summary>Which argument of #() a name is: 1 for % and %1, 0 for %&amp;, and null for any other name.</summary>
    public static int? ArgumentNumber(string name) => name switch
    {
        "%" => 1,
        "%&" => 0,
        ['%', >= '1' and <= '9', ..] when int.TryParse(name.AsSpan(1), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var number) && number <= MostArguments => number,
        _ => null
    };

    /// <summary>The parameters for the arguments written, each under the name it is written with.</summary>
    public static SExprBase[] Parameters(IReadOnlyDictionary<int, string> written)
    {
        var parameters = new List<SExprBase>();
        var most = written.Keys.DefaultIfEmpty(0).Max();
        for (var number = 1; number <= most; number++)
            parameters.Add(new Symbol(written.GetValueOrDefault(number) ?? $"%{number}"));
        if (written.TryGetValue(0, out var rest))
        {
            parameters.Add(new Symbol("&"));
            parameters.Add(new Symbol(rest));
        }

        return [.. parameters];
    }

    /// <summary>Notes how an argument is written, and gives how it was first written.</summary>
    public static string FirstSpelling(Dictionary<int, string> written, int number, string name) =>
        written.TryAdd(number, name) ? name : written[number];

    /// <summary>Calls <paramref name="found"/> with some code and everything written in it, quoted or not.</summary>
    public static void Each(SExprBase code, Action<SExprBase> found)
    {
        found(code);
        switch (code)
        {
            case List list:
                foreach (var item in list) Each(item, found);
                break;
            case VectorValue vector:
                foreach (var item in vector.Items) Each(item, found);
                break;
            case SetValue set:
                foreach (var item in set.Items) Each(item, found);
                break;
            case MapValue map:
                foreach (var (key, value) in map.Items)
                {
                    Each(key, found);
                    Each(value, found);
                }

                break;
        }
    }

    /// <summary>Calls <paramref name="found"/> with every name written in some code, quoted or not.</summary>
    public static void EachSymbol(SExprBase code, Action<Symbol> found) => Each(code, item =>
    {
        if (item is Symbol symbol) found(symbol);
    });

    /// <summary>The #() that reads back as the list, or null if no #() does.</summary>
    public static string? Written(List list) =>
        list is { Count: 3, First: Symbol { Package: null, Name: Head } } && list[1] is VectorValue parameters
            && list[2] is List body
            ? Shorthand(parameters, body)
            : null;

    private static string? Shorthand(VectorValue parameters, List body)
    {
        var written = new Dictionary<int, string>();
        var oneName = true;
        var nested = false;
        EachSymbol(body, symbol =>
        {
            if (symbol.Package is not null) return;
            if (symbol.Name == Head) nested = true;
            else if (ArgumentNumber(symbol.Name) is { } number)
                oneName &= FirstSpelling(written, number, symbol.Name) == symbol.Name;
        });
        if (nested || !oneName) return null;

        var expected = Parameters(written);
        return parameters.Items.Length == expected.Length
               && parameters.Items.Zip(expected).All(pair => pair.First is Symbol { Package: null } a && a.Name == ((Symbol)pair.Second).Name)
            ? "#" + body.ToSyntax()
            : null;
    }
}
