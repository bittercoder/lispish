namespace Lispish;

// What editing help says of the words a type is written with: each operator's signature, and a line on each type.
internal static class TypeHelp
{
    public sealed record Entry(string Signature, string Doc, string Example);

    public static readonly IReadOnlyDictionary<string, Entry> Operators = ReadOperators();

    // What TypeOperators.lsp declares.
    private static Dictionary<string, Entry> ReadOperators()
    {
        using var stream = typeof(TypeHelp).Assembly.GetManifestResourceStream("Lispish.TypeOperators.lsp")!;
        using var reader = new StreamReader(stream);
        return Parser.ParseAll(reader.ReadToEnd()).Cast<List>()
            .Select(quoted => ((List)quoted.ToArray()[1]).ToArray()).ToDictionary(
            parts => ((Symbol)parts[1]).Name,
            parts => new Entry(
                $"({string.Join(' ', ((VectorValue)parts[3]).Items.Select(word => word.ToSyntax()).Prepend(((Symbol)parts[1]).Name))})",
                ((StringValue)parts[2]).Value, ((StringValue)parts[4]).Value));
    }

    private static readonly Dictionary<string, string> Types = new()
    {
        ["Any"] = "Anything, nil included.", ["Object"] = "Anything but nil.", ["nil"] = "Only nil.",
        ["Nothing"] = "No value, as of a method that returns nothing.", ["Integer"] = "A whole number of any size.",
        ["Number"] = "A number of any kind.", ["Byte"] = "A whole number from 0 to 255.", ["Int16"] = "A 16-bit whole number.",
        ["Int32"] = "A 32-bit whole number, C#'s int.", ["Int64"] = "A 64-bit whole number, C#'s long.",
        ["BigInteger"] = "A whole number too large for Int64.", ["Ratio"] = "An exact fraction, such as 1/3.",
        ["Single"] = "A 32-bit floating point number.", ["Double"] = "A 64-bit floating point number.",
        ["Decimal"] = "A base 10 number, for money.", ["String"] = "Text.", ["Char"] = "One character.",
        ["Boolean"] = "true or false.", ["Guid"] = "A globally unique identifier.", ["DateTime"] = "A date and time.",
        ["Keyword"] = "A keyword, such as :name.", ["Symbol"] = "A symbol.", ["List"] = "A list.", ["Vector"] = "A vector.",
        ["Set"] = "A set.", ["Map"] = "A map.", ["LazySeq"] = "A lazy sequence.", ["Array"] = "A .NET array.",
        ["Seq"] = "Anything that can be walked.", ["Function"] = "A function.", ["Atom"] = "An atom.", ["TRef"] = "A tref.",
        ["Pid"] = "A process's id.", ["Ref"] = "A reference.",
        ["Chan"] = "A channel.", ["Agent"] = "An agent.", [DictionaryTypes.Name] = "A .NET dictionary that can change, as mutable-dict makes.",
        ["Frame"] = "A data frame.", ["GroupedFrame"] = "A frame in groups, as f/group-by gives.",
        ["Plan"] = "A lazy plan that gives a frame."
    };

    public static string? DocOf(string name) =>
        Types.GetValueOrDefault(name) ?? Operators.GetValueOrDefault(name)?.Doc;
}
