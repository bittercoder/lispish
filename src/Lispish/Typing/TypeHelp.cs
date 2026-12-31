namespace Lispish;

// What editing help says of the words a type is written with: each operator's signature, and a line on each type.
internal static class TypeHelp
{
    public sealed record Entry(string Signature, string Doc, string Example);

    public static readonly IReadOnlyDictionary<string, Entry> Operators = new Dictionary<string, Entry>
    {
        ["or"] = new("(or type type...)", "A value of any one of the types. (or T nil) lets nil be given.",
            "(defn f [(x :type (or String nil))] x)"),
        ["where"] = new("(where type test description)", "A value of the type for which the test is true. The description is what errors say was expected.",
            "(defn f [(n :type (where Integer even? \"an even number\"))] n)"),
        ["one-of"] = new("(one-of value...)", "One of the values listed, and no other. A value may be written (value \"description\").",
            "(defn f [(mode :type (one-of :fast :slow))] mode)"),
        ["suggest"] = new("(suggest value...)", "Offers the values listed, and takes any other too.",
            "(defn f [(format :type (suggest :csv :tsv))] format)"),
        ["Integer"] = new("(Integer [:min n] [:max n])", "A whole number, optionally bounded.",
            "(defn f [(port :type (Integer :min 1 :max 65535))] port)"),
        ["Number"] = new("(Number [:min n] [:max n])", "A number of any kind, optionally bounded.",
            "(defn f [(rate :type (Number :min 0))] rate)"),
        ["String"] = new("(String [:min-length n] [:max-length n] [:matches pattern])", "Text, optionally bounded in length or held to a pattern.",
            "(defn f [(code :type (String :min-length 3))] code)"),
        ["List"] = new("(List type [:min-length n] [:max-length n])", "A list of items of one type.", "(List String)"),
        ["Vector"] = new("(Vector type [:min-length n] [:max-length n])", "A vector of items of one type.", "(Vector Integer)"),
        ["Set"] = new("(Set type [:min-length n] [:max-length n])", "A set of items of one type.", "(Set Keyword)"),
        ["LazySeq"] = new("(LazySeq type)", "A lazy sequence of items of one type.", "(LazySeq Integer)"),
        ["Array"] = new("(Array type [:min-length n] [:max-length n])", "A .NET array of items of one type.", "(Array Byte)"),
        ["Seq"] = new("(Seq type [:min-length n] [:max-length n])", "Anything that can be walked, with items of one type.", "(Seq String)"),
        ["Map"] = new("(Map key value [:min-length n] [:max-length n])", "A map with keys and values of the types given.", "(Map Keyword String)"),
        ["Tuple"] = new("(Tuple type...)", "A list or vector of a fixed length, with a type for each place, as a .NET method with out parameters gives.",
            "(defn f [(pair :type (Tuple Boolean Int32))] pair)"),
        ["fn"] = new("(fn [type...] result)", "A function. & before the last type is for any number of further arguments.",
            "(defn f [(test :type (fn [Integer] Boolean))] (test 1))"),
        ["Frame"] = new("(Frame columns)", "A data frame with these columns and no others. (Frame (open {...})) may have more, and (Frame Sale) has the fields of a record.",
            "(Frame {:fruit String :units (or Int64 nil)})"),
        ["Plan"] = new("(Plan columns)", "A lazy plan that gives a frame of these columns. The columns are checked before a program runs.",
            "(Plan {:units Int64})"),
        ["Optional"] = new("(Optional type)", "For a key of a shape that may be left out.",
            "(defn f [(to :type {:city String :zip (Optional String)})] to)"),
    };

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
        ["Chan"] = "A channel.", ["Agent"] = "An agent.",
        ["Frame"] = "A data frame.", ["GroupedFrame"] = "A frame in groups, as f/group-by gives.",
        ["Plan"] = "A lazy plan that gives a frame."
    };

    public static string? DocOf(string name) =>
        Types.GetValueOrDefault(name) ?? Operators.GetValueOrDefault(name)?.Doc;
}
