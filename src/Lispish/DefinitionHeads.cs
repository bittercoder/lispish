namespace Lispish;

// The heads of the forms that define a name or make a function, for what reads code without running it. A head is
// given without lisp/. Removing a form is removing its row.
internal static class DefinitionHeads
{
    [Flags]
    private enum Kind
    {
        Define = 1, // (define name value), and for some (define (name parameter...) body...)
        Defn = 2, // (defn name [doc] [parameter...] body...)
        Lambda = 4, // (fn [parameter...] body...)
        Async = 8
    }

    private static readonly Dictionary<string, Kind> Rows = new(StringComparer.Ordinal)
    {
        ["define"] = Kind.Define,
        ["define-async"] = Kind.Define | Kind.Async,
        ["def"] = Kind.Define,
        ["defn"] = Kind.Defn,
        // A key is declared as a function is, so that it is completed and its arguments checked like one.
        ["defmeta"] = Kind.Defn,
        ["defn-async"] = Kind.Defn | Kind.Async,
        ["lambda"] = Kind.Lambda,
        ["fn"] = Kind.Lambda,
        ["async-lambda"] = Kind.Lambda | Kind.Async,
        ["fn-async"] = Kind.Lambda | Kind.Async
    };

    private static bool Has(string head, Kind kind) => Rows.TryGetValue(head, out var row) && (row & kind) != 0;

    public static bool IsDefine(string head) => Has(head, Kind.Define);

    public static bool IsDefn(string head) => Has(head, Kind.Defn);

    public static bool IsDefinition(string head) => Has(head, Kind.Define | Kind.Defn);

    public static bool IsLambda(string head) => Has(head, Kind.Lambda);

    public static bool IsAsync(string head) => Has(head, Kind.Async);

    public static IEnumerable<string> Functions => Rows.Keys.Where(head => Has(head, Kind.Lambda | Kind.Defn));
}
