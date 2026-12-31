using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>A name that a top-level form defines.</summary>
internal sealed record Definition(string Name, string Form, int SymbolKind, int NameStart, int NameEnd, int Start, int End)
{
    /// <summary>For a name that import gives to a type, the type as it is written; otherwise null.</summary>
    public string? Aliased { get; init; }

    /// <summary>The head that was written, where <see cref="Form"/> is of what it makes, as deftype makes a record.</summary>
    public string? Head { get; init; }

    /// <summary>The head that was written.</summary>
    public string WrittenForm => Head ?? Form;

    /// <summary>Whether the form does not parse, so that only its names and parameters can be relied on.</summary>
    public bool Broken { get; init; }

    /// <summary>
    /// The form's first line, as the name's signature. For a defn whose parameters are below that line, its head, name and
    /// parameters.
    /// </summary>
    public string Signature(string text)
    {
        var form = text[Start..End];
        var newline = form.IndexOf('\n');
        if (newline < 0) return form.TrimEnd();
        return SplitDefn(form, newline) ?? form[..newline].TrimEnd();
    }

    // A docstring puts the parameters of a defn below its first line.
    private static string? SplitDefn(string form, int newline)
    {
        if (Syntax.OfPiece(form).Top.FirstOrDefault() is not { } node
            || TextDefinition.Of(form, node) is not { } found || found.Parameters.End <= newline)
            return null;
        var head = node.Children[0].TextIn(form);
        return DefinitionHeads.IsDefn(Evaluator.Unprefixed(head))
            ? $"({head} {found.Name.TextIn(form)} [{string.Join(' ', found.Parameters.Children.Select(p => p.TextIn(form)))}]"
            : null;
    }
}

/// <summary>Finds what a document defines at its top level.</summary>
internal static class Definitions
{
    internal const int Class = 5, Method = 6, Interface = 11, Function = 12, Variable = 13, Struct = 23;

    /// <summary>
    /// The definitions in the order written. A form that does not parse gives what can be read from it, and does not stop
    /// the others from being read.
    /// </summary>
    public static IReadOnlyList<Definition> Find(string text, FormRegistry? known = null)
    {
        var half = HalfWritten.Of(text);
        var forms = half.Parsed;

        var index = new TextIndex(text);
        var found = new List<Definition>();
        var seen = new FormsInText(
            known ?? Evaluator.CoreForms, () => Defining.Names(forms), () => MacroShapes.Declared(forms));
        foreach (var form in forms)
        {
            if (form is List { Count: >= 2 } union && union.First is Symbol { Package: null, Name: "defunion" } unionHead)
            {
                AddUnion(text, index, union, unionHead, found);
                continue;
            }

            if (form is not List list) continue;
            foreach (var (written, kind) in Defining.In(list, seen))
            {
                if (written is not Symbol name || !name.Position.IsKnown) continue;

                var start = index.Offset(list.Position);
                var nameStart = index.Offset(name.Position);
                if (Parser.EndOfExpression(text, start) is not { } end) continue;
                var distinct = DistinctTypes.Is(list);
                found.Add(new Definition(name.Name, distinct ? "defrecord" : ((Symbol)list.First).Name, distinct ? Struct : SymbolKindOf(kind), nameStart, nameStart + name.Name.Length, start, end)
                {
                    Head = distinct ? "deftype" : null,
                    Aliased = kind == DefinitionKind.TypeAlias
                        ? TypeAliases.In(list).First(a => a.Name.Name == name.Name).Type
                        : null
                });
            }
        }

        if (half.IsWhole) return found;

        var shapes = FormsInText.Of(text, known ?? Evaluator.CoreForms);
        foreach (var form in half.Broken)
            foreach (var (name, kind) in Defining.In(text, form, shapes))
                found.Add(new Definition(text[name.Start..name.End], text[form.Children[0].Start..form.Children[0].End],
                    SymbolKindOf(kind), name.Start, name.End, form.Start, form.End) { Broken = true });
        return [.. found.OrderBy(d => d.Start)];
    }

    // A union is a name, and each case a record of its own, so that their accessors and tests are known.
    private static void AddUnion(string text, TextIndex index, List form, Symbol head, List<Definition> found)
    {
        var start = index.Offset(form.Position);
        if (Parser.EndOfExpression(text, start) is not { } end) return;
        if (form.ElementAt(1) is Symbol { Position.IsKnown: true } written)
        {
            var name = GenericName.Bare(written);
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

    private static int SymbolKindOf(DefinitionKind kind) => kind switch
    {
        DefinitionKind.Function or DefinitionKind.Macro or DefinitionKind.Generic => Function,
        DefinitionKind.Method => Method,
        DefinitionKind.Record => Struct,
        DefinitionKind.Class or DefinitionKind.TypeAlias => Class,
        DefinitionKind.Interface => Interface,
        _ => Variable
    };
}
