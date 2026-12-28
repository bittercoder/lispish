namespace Lispish;

/// <summary>
/// What to write in Lispish where a name from another language was written. It is only looked in for a name that
/// nothing has, so an entry for a name that a program or a library goes on to define does no harm.
/// </summary>
internal static class ForeignNames
{
    private static readonly Dictionary<string, string> Hints = new(StringComparer.Ordinal);

    public static string? Hint(string name) => Hints.GetValueOrDefault(name);

    static ForeignNames()
    {
        Add("Lispish defines a function with defn, as in (defn add [a b] (+ a b)).", "defun", "defn-");
        Add("Lispish makes a function with fn, as in (fn [x] (+ x 1)).", "fun", "func", "function", "λ");
        Add("Lispish names a value with def, as in (def total 10).",
            "defvar", "defparameter", "defconstant", "const", "var", "val");
        Add("Lispish changes a variable with set!, as in (set! total 10).", "setq", "setf");
        Add("Lispish runs expressions one after another with do, as in (do (println 1) 2).", "progn", "begin");
        Add("let can use a name in the ones after it, as in (let [a 1 b (+ a 1)] b).", "let*");

        Add("Lispish calls it a tref, as in (def total (tref 0)).", "ref", "make-ref", "newTVar", "tvar");
        Add("(swap! r f) changes a tref inside dosync, as in (dosync (swap! total + 10)).", "alter", "modifyTVar");
        Add("(reset! r value) sets a tref inside dosync, as in (dosync (reset! total 0)).", "ref-set", "writeTVar");
        Add("Lispish runs a transaction with dosync, as in (dosync (swap! total inc)).", "atomically", "atomic");

        Add("Lispish writes it nil.", "Nil", "NIL", "null", "NULL", "None", "undefined");
        Add("Lispish writes it true.", "True", "TRUE");
        Add("Lispish writes it false.", "False", "FALSE");
        Add("(nil? x) asks whether x is nil, and (empty? x) whether a collection has no items.", "null?", "isnil", "nil-p");

        Add("(= a b) asks whether two values are equal.", "==", "===", "equal", "equal?", "eql", "equalp", "eqv?");
        Add("(not= a b) asks whether two values differ.", "/=", "!==", "<>");
        Add("Lispish writes these and, or and not, as in (and a (not b)).", "&&", "||", "!");
        Add("(mod a b) gives the remainder.", "%", "modulo", "remainder");
        Add("(inc x) gives one more than x.", "++", "1+", "add1");
        Add("(dec x) gives one less than x.", "--", "1-", "sub1");

        Add("doseq runs its body for each item, as in (doseq [x items] (println x)).",
            "foreach", "for-each", "dolist");
        Add("(while test body...) repeats its body while the test is true, as in (while (not done) (step)).", "until");
        Add("Lispish calls it map, as in (map inc items).", "mapcar", "mapv", "mapl");
        Add("Lispish calls it unless, as in (unless done (println \"not yet\")).", "when-not", "if-not");

        Add("(println x) writes a line, as in (println \"hello\").",
            "puts", "echo", "print-line", "printfn", "console.log", "console/log", "writeln", "prn");
        Add("To see a value on its way through, print it and give it back: (do (println x) x).", "tap", "tap>", "dbg", "trace");

        Add("(count coll) gives the number of items, and (.Length s) the length of a string.",
            "len", "length", "size", "string-length");
        Add("(.Substring s start length) gives part of a string, as in (.Substring \"hello\" 1 3).",
            "subs", "substr", "substring", "str/subs");
        Add("(.Split s \\,) splits a string at a character.", "split", "str/split", "string/split", "split-string");
        Add("(.ToUpper s) gives a string in capitals.",
            "upper-case", "str/upper-case", "string-upcase", "upper", "toupper", "uppercase");
        Add("(.ToLower s) gives a string in small letters.",
            "lower-case", "str/lower-case", "string-downcase", "lower", "tolower", "lowercase");
        Add("(.Trim s) takes the spaces off both ends of a string.", "trim", "str/trim", "string-trim");
        Add("(.Replace s \"old\" \"new\") replaces text in a string.", "replace", "str/replace", "string-replace");
        Add("(.StartsWith s \"ab\") and (.EndsWith s \"yz\") ask how a string starts and ends.",
            "starts-with?", "str/starts-with?", "ends-with?", "str/ends-with?");
        Add("(.Contains s \"ab\") asks whether a string holds some text.", "includes?", "str/includes?");
        Add("(join \", \" items) puts items together as text, with the separator between them.", "str/join", "string/join");
        Add("(str a b) puts values together as text.", "string-append", "strcat");
        Add("($ \"Hello {name}\") puts values into a string.", "#", "#f", "#$");

        Add("(System.Int32:Parse \"12\") reads a number from a string.",
            "parse-int", "Integer/parseInt", "parseInt", "str->int", "string->number", "atoi");
        Add("(str x) gives a value as text.", "number->string", "int->string", "tostring", "to-string");

        Add("(System.IO.File:ReadAllText path) reads a file as a string.", "slurp", "read-file", "file/read", "read-text");
        Add("(System.IO.File:WriteAllText path text) writes a string to a file.", "spit", "write-file", "file/write");
        Add("lispish.frames reads JSON that holds rows: (require lispish.frames :as f), then (f/parse-json text). "
            + "For other JSON, use (System.Text.Json.JsonDocument:Parse text).",
            "json/parse", "parse-json", "json-parse", "JSON.parse", "json/read-str");

        Add("Lispish has no assert. Stop with a message of your own: (unless (> n 0) (raise-error \"n must be positive\")).",
            "assert");
        Add("(raise-error \"what went wrong\") raises an error.", "error", "raise", "ex-info");
        Add("let names values for its body, as in (let [x 1] x).", "binding", "letrec", "where-let");
        Add("(str :id) gives a keyword as text, with its colon.", "name", "symbol-name");
        Add("(show-image bytes) makes a picture to display, as in (display (show-image bytes)).", "image");
        Add("(doc name) says what a name does, as in (doc map).", "help");
        Add("To leave the REPL, write (exit) or press Ctrl+D.", "quit");
        Add("The first form of a file that is a module is (module name (export name...)), and (require name) loads one.",
            "ns");
    }

    private static void Add(string hint, params ReadOnlySpan<string> names)
    {
        foreach (var name in names) Hints.Add(name, hint);
    }
}
