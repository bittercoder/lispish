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

    private const string Records =
        "(defrecord Order [(id :type Integer) (total :type Integer)])\n(def other {:bundle 1})\n";
    private const string Shapes = "(defunion Shape (circle (r :type Double)) (sq (s :type Double)))\n";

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
        // Members of a .NET value, where its type is known.
        ("", "(defn f [(s :type String)] (.| s", "ToUpper Length", "System"),
        ("", "(defn f [(s :type String)] (.ToU| s", "ToUpper ToUpperInvariant", "Length"),
        // The keys of what is read.
        (Records, "(defn f [(o :type Order)] (:|", ":id :total", ""),
        (Records, "(defn f [(o :type Order)] (:| o", ":id :total", ":bundle"),
        (Order, "(defn f [(o :type Order)] (:s| o", ":size", ":cups"),
        // The cases and values of what is matched or compared. A _ stands for a space.
        (Shapes, "(defn f [(s :type Shape)] (match s (|", "circle_r sq_s", ""),
        (Shapes, "(defn f [(s :type Shape)] (match s |", "(circle_r) (sq_s)", ""),
        (Shapes, "(defn f [(s :type Shape)] (match s (circle r) r (|", "sq_s", "circle_r"),
        ("", "(defn f [(c :type (one-of :a :b))] (match c |", ":a :b", ""),
        ("", "(defn f [(c :type (one-of :a :b))] (match c :a 1 |", ":b", ":a"),
        ("", "(defn f [(c :type (one-of :a :b))] (case c |", ":a :b", ""),
        ("", "(defn f [(c :type (one-of :a :b))] (case c :a 1 :|", ":b", ":a"),
        ("", "(defn f [(c :type (one-of :a :b))] (= c |", ":a :b", ""),
        ("", "(defn f [(c :type (one-of :a :b))] (= :| c", ":a :b", ""),
        (Colour, "(defn f [(c :type Colour)] (match c |", ":red :green", ""),
        // A guarded arm does not cover its case or value, and a case is found by its name.
        (Shapes, "(defn f [(s :type Shape)] (match s (circle r) :when true r (|", "circle_r sq_s", ""),
        ("", "(defn f [(c :type (one-of :a :b))] (match c :a :when true 1 |", ":a :b", ""),
        (Shapes, "(defn f [(s :type Shape)] (match s cir|", "(circle_r)", "(sq_s)"),
        ("(defn paint [(c :type (one-of :red :green))] c)\n",
            "(defn f [(shade :type (one-of :red :green))] (paint sh|", "shade", ":red"),
        // Names that fit the parameter.
        (Records, "(defn ship [(o :type Order)] o)\n(defn f [(o :type Order) (n :type Integer)] (ship |", "o", "n"),
        // Types, without the C# names.
        ("", "(defn f [(x :type |", "String Integer Boolean", "bool int string byte object"),
        (Shapes, "(def (x :type |", "Shape", "int"),
    ];

    // The definitions, the call with the cursor at |, and what has to be offered before anything else, in any order.
    private static readonly (string Setup, string Call, string First)[] Ordered =
    [
        (Records, "(defn f [(o :type Order)] (:|", ":id :total"),
        ("(defrecord Point [x y])\n(defenum Size :s :l)\n(deftype Cup {:n Integer})\n", "(defn f [(x :type |", "Cup Point Size"),
        ("", "(defn f [(x :type |", "String Integer Boolean"),
        ("(defclass Person)\n(definterface IShape)\n(defexception Oops [])\n", "(defn f [(x :type |", "IShape Oops Person"),
        ("(defn ship [(n :type Integer)] n)\n", "(defn f [(zed :type Integer) (abc :type String)] (ship |", "zed"),
        ("(defn ship [(n :type Integer)] n)\n", "(defn f [(zed :type Integer) (abc :type String)] (ship z|", "zed"),
    ];

    public static TheoryData<int, bool> AllOrdered()
    {
        var data = new TheoryData<int, bool>();
        for (var i = 0; i < Ordered.Length; i++)
        {
            data.Add(i, false);
            data.Add(i, true);
        }

        return data;
    }

    public static (string Setup, string Code, int Cursor, string[] First) OrderedRow(int index, bool closed)
    {
        var (setup, call, first) = Ordered[index];
        var cursor = call.IndexOf('|');
        var code = call.Remove(cursor, 1);
        return (setup, closed ? Close(code) : code, cursor, Names(first));
    }

    private static string[] Names(string written) =>
        [.. written.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => n.Replace('_', ' '))];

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
        return (setup, code, cursor, Names(has), Names(lacks));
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
