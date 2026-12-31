namespace Lispish.EditorHelp;

/// <summary>
/// What each editor offers for types and sets of values. Every row is asked with the code open and closed.
/// </summary>
internal static class EditorHelpRows
{
    private const string Frames = "(require lispish.frames :as f)\n";
    private const string Colour = "(defenum Colour :red (:green \"go\"))\n(defn paint [(c :type Colour)] c)\n";

    private const string Order =
        "(defenum Size :small :large)\n(deftype Order {:size Size :cups Integer})\n(defn cost [(o :type Order)] o)\n";

    // The definitions, the call with the cursor at |, what has to be offered and what must not be.
    private static readonly (string Setup, string Call, string Has, string Lacks)[] Rows =
    [
        // Types.
        ("", "(defn f [(x |", ":type", ""),
        ("(defrecord Point [x y])\n", "(defn f [(x :type |", "String Integer Point or one-of where", ""),
        ("", "(defn f [(x :type (|", "Integer String or one-of suggest where List", ""),
        ("", "(defn f [(x :type (Integer |", ":min :max", ":min-length"),
        ("", "(defn f [(x :type (String |", ":min-length :matches", ":min"),
        ("", "(defn f [(x :type (or |", "String nil", ""),
        ("", "(def (port :type |", "Integer", ""),
        ("", "(defn f [&key (mode :| :type (one-of :fast :slow))", ":fast :slow", ""),
        // Values at an argument.
        ("", "(supervisor |", ":one-for-one :one-for-all :rest-for-one", ""),
        ("", "(supervisor :|", ":one-for-one :rest-for-one", ":max-restarts :per"),
        ("", "(supervisor :one-|", ":one-for-one :one-for-all", ":rest-for-one"),
        (Frames, "(f/join a b :how |", ":inner :anti", ""),
        ("", "(dosync :isolation :|", ":snapshot :serializable", ":isolation"),
        ("", "(sharing-check :|", ":off :warn :strict", ""),
        ("", "(set-error-mode! a :|", ":fail :continue", ""),
        ("", "(agent 0 :error-mode :|", ":fail :continue", ""),
        ("", "(chan 1 :|", ":drop :slide", ""),
        ("", "(raise-error \"no\" :confidence :|", ":certain :likely :suggestion", ""),
        ("(defn g [n]\n", "(check-arg n true \"x\" :confidence :|", ":certain :likely", ""),
        ("", "(spawn supervisor |", ":one-for-one", ""),
        ("", "(child :s supervisor :|", ":one-for-all", ""),
        (Colour, "(paint |", ":red :green", ""),
        ("(defn say [(v :type (one-of :lo :hi))] v)\n", "(say :|", ":lo :hi", ""),
        // Inside a dictionary that a shape describes, as the types tutorial says.
        (Order, "(cost {|", ":size :cups", ""),
        (Order, "(cost {:size :|", ":small :large", ""),
    ];

    public static TheoryData<int, bool> All()
    {
        var data = new TheoryData<int, bool>();
        for (var i = 0; i < Rows.Length; i++)
        {
            data.Add(i, false);
            data.Add(i, true);
        }

        return data;
    }

    // The text to define first and the code being typed, with where the cursor is in it, and what is expected.
    public static (string Setup, string Code, int Cursor, string[] Has, string[] Lacks) Row(int index, bool closed)
    {
        var (setup, call, has, lacks) = Rows[index];
        var cursor = call.IndexOf('|');
        var code = call.Remove(cursor, 1);
        if (closed) code = Close(code);
        return (setup, code, cursor, has.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            lacks.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string Close(string code)
    {
        var open = new Stack<char>();
        var text = false;
        for (var i = 0; i < code.Length; i++)
        {
            if (code[i] == '"') text = !text;
            else if (!text && code[i] is '(' or '[') open.Push(code[i] == '(' ? ')' : ']');
            else if (!text && code[i] is ')' or ']') open.Pop();
        }

        return code + string.Concat(open);
    }
}
