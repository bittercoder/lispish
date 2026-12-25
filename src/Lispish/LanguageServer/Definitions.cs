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
    public static IReadOnlyList<Definition> Find(string text, FormRegistry? forms = null) => TryFind(text, forms) ?? [];

    /// <summary>The definitions in the order written, or null if the text does not parse.</summary>
    public static IReadOnlyList<Definition>? TryFind(string text, FormRegistry? known = null)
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
            if (form is List { Count: >= 2 } union && union.First is Symbol { Package: null, Name: "defunion" } unionHead)
            {
                AddUnion(text, index, union, unionHead, found);
                continue;
            }

            if (form is not List { Count: >= 2 } list || list.First is not Symbol { Package: null } head)
                continue;
            var (kind, written) = known?.Find(head) is { Native: not null } native
                ? ((int?)Variable, Defined(native.PartsOf(list), list))
                : (KindOf(head.Name, list), NameOf(list.ElementAt(1)));
            if (kind is not { } || written is not Symbol name || !name.Position.IsKnown) continue;

            var start = index.Offset(list.Position);
            var nameStart = index.Offset(name.Position);
            if (Parser.EndOfExpression(text, start) is not { } end) continue;
            found.Add(new Definition(name.Name, head.Name, kind.Value, nameStart, nameStart + name.Name.Length, start, end));
        }

        return found;
    }

    // The name that a host's form defines, by the part that says so.
    private static SExprBase? Defined(IReadOnlyList<FormPart>? parts, List form)
    {
        var matcher = PartMatcher.ForForm(parts);
        foreach (var item in form.Rest)
            if (matcher.Next(item).IsDefinition)
                return item;
        return null;
    }

    // A union is a name, and each case a record of its own, so that their accessors and tests are known.
    private static void AddUnion(string text, TextIndex index, List form, Symbol head, List<Definition> found)
    {
        var start = index.Offset(form.Position);
        if (Parser.EndOfExpression(text, start) is not { } end) return;
        if (form.ElementAt(1) is Symbol { Position.IsKnown: true } name)
        {
            var at = index.Offset(name.Position);
            found.Add(new Definition(name.Name, head.Name, Interface, at, at + name.Name.Length, start, end));
        }

        foreach (var item in form.Skip(2))
        {
            if (item is not List { Count: >= 1 } c || c.First is not Symbol { Position.IsKnown: true } caseName) continue;
            var at = index.Offset(caseName.Position);
            found.Add(new Definition(caseName.Name, head.Name, Struct, at, at + caseName.Name.Length, start, end));
        }
    }

    public static JsonArray Symbols(string text, FormRegistry? forms = null)
    {
        var index = new TextIndex(text);
        var result = new JsonArray();
        foreach (var d in Find(text, forms))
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
        "defmacro" or "defpattern" or "defgeneric" => Function,
        "defmethod" => Method,
        "defrecord" => Struct,
        "defclass" or "defexception" => Class,
        "definterface" or "defprotocol" => Interface,
        _ => null
    };

    // The name in a form's second place, which is the first of a list when the form also gives the parameters.
    private static SExprBase? NameOf(SExprBase second) => second is List { Count: > 0 } list ? list.First : second;
}
