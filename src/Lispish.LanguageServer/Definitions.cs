using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>A name that a top-level form defines.</summary>
internal sealed record Definition(string Name, string Form, int SymbolKind, int NameStart, int NameEnd, int Start, int End)
{
    /// <summary>The form's first line, as the name's signature.</summary>
    public string Signature(string text)
    {
        var form = text[Start..End];
        var newline = form.IndexOf('\n');
        return (newline < 0 ? form : form[..newline]).TrimEnd();
    }
}

/// <summary>Finds what a document defines at its top level.</summary>
internal static class Definitions
{
    private const int Class = 5, Method = 6, Interface = 11, Function = 12, Variable = 13, Struct = 23;

    /// <summary>The definitions in the order written; none if the text does not parse.</summary>
    public static IReadOnlyList<Definition> Find(string text) => TryFind(text) ?? [];

    /// <summary>The definitions in the order written, or null if the text does not parse.</summary>
    public static IReadOnlyList<Definition>? TryFind(string text)
    {
        IReadOnlyList<SExprBase> forms;
        try
        {
            forms = Parser.ParseAll(text);
        }
        catch (ParseException)
        {
            return null;
        }

        var index = new TextIndex(text);
        var found = new List<Definition>();
        foreach (var form in forms)
        {
            if (form is not List { Count: >= 2 } list || list.First is not Symbol { Package: null } head
                || KindOf(head.Name, list) is not { } kind
                || NameOf(list.ElementAt(1)) is not Symbol { } name || !name.Position.IsKnown)
                continue;

            var start = index.Offset(list.Position);
            var nameStart = index.Offset(name.Position);
            if (Parser.EndOfExpression(text, start) is not { } end) continue;
            found.Add(new Definition(name.Name, head.Name, kind, nameStart, nameStart + name.Name.Length, start, end));
        }

        return found;
    }

    public static JsonArray Symbols(string text)
    {
        var index = new TextIndex(text);
        var result = new JsonArray();
        foreach (var d in Find(text))
            result.Add(new JsonObject
            {
                ["name"] = d.Name,
                ["detail"] = d.Form,
                ["kind"] = d.SymbolKind,
                ["range"] = index.Range(d.Start, d.End),
                ["selectionRange"] = index.Range(d.NameStart, d.NameEnd)
            });
        return result;
    }

    // What a definition form of a name makes, or null if the form defines nothing.
    private static int? KindOf(string head, List form) => head switch
    {
        "define" => form.ElementAt(1) is List || form.Count > 2 && form.ElementAt(2) is List { First: Symbol { Name: "lambda" } }
            ? Function
            : Variable,
        "defmacro" or "defgeneric" => Function,
        "defmethod" => Method,
        "defrecord" => Struct,
        "defclass" or "defexception" => Class,
        "definterface" or "defprotocol" => Interface,
        _ => null
    };

    // The name in a form's second place, which is the first of a list when the form also gives the parameters.
    private static SExprBase? NameOf(SExprBase second) => second is List { Count: > 0 } list ? list.First : second;
}
