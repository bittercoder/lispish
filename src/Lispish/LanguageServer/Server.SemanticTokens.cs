using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>
/// Semantic tokens. Strings, numbers, comments and keywords come from reading the text, which works while it is being
/// typed; names come from the resolver, so a local, a parameter, a definition and a use are told apart, and from what a
/// name stands for (a special form, a macro, a function, a type or a value).
/// </summary>
internal sealed partial class Server
{
    private static readonly string[] TokenTypes =
        ["function", "macro", "variable", "parameter", "type", "keyword", "string", "number", "comment", "property"];

    private static readonly string[] TokenModifiers = ["declaration", "defaultLibrary"];

    private static JsonObject SemanticTokensCapability() => new()
    {
        ["legend"] = new JsonObject
        {
            ["tokenTypes"] = new JsonArray([.. TokenTypes.Select(t => (JsonNode)t)]),
            ["tokenModifiers"] = new JsonArray([.. TokenModifiers.Select(t => (JsonNode)t)])
        },
        ["full"] = true,
        ["range"] = true
    };

    private readonly record struct Token(int Start, int End, string Type, int Modifiers);

    private const int Declaration = 1, DefaultLibrary = 2;

    private JsonNode? SemanticTokens(JsonNode? parameters, bool range)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var tokens = TokensOf(UriOf(parameters), text);
        if (range)
        {
            var r = parameters["range"]!;
            var (from, to) = (index.Offset((int)r["start"]!["line"]!, (int)r["start"]!["character"]!),
                index.Offset((int)r["end"]!["line"]!, (int)r["end"]!["character"]!));
            tokens = [.. tokens.Where(t => t.End > from && t.Start < to)];
        }

        var data = new JsonArray();
        var (previousLine, previousCharacter) = (0, 0);
        foreach (var token in tokens)
        {
            // A token that runs over lines is one for each line.
            for (var start = token.Start; start < token.End;)
            {
                var (line, character) = index.PositionOf(start);
                var newline = text.IndexOf('\n', start);
                var lineEnd = newline < 0 ? text.Length : newline;
                var end = Math.Min(token.End, lineEnd);
                if (end > start && text[end - 1] == '\r') end--;
                if (end > start)
                {
                    data.Add(line - previousLine);
                    data.Add(line == previousLine ? character - previousCharacter : character);
                    data.Add(end - start);
                    data.Add(Array.IndexOf(TokenTypes, token.Type));
                    data.Add(token.Modifiers);
                    (previousLine, previousCharacter) = (line, character);
                }

                start = lineEnd + 1;
            }
        }

        return new JsonObject { ["data"] = data };
    }

    private List<Token> TokensOf(string uri, string text)
    {
        var tokens = new List<Token>();
        var styles = Highlighter.Classify(text, names: false, FormsFor(uri));
        var resolver = EditingResolverOf(uri, text);
        var half = HalfWritten.Of(text);
        var covered = new HashSet<int>();
        if (resolver is not null)
        {
            var definitions = Definitions.Find(text, FormsFor(uri));
            var file = _workspace.Find(uri);
            foreach (var use in resolver.Uses)
            {
                var isCall = IsHead(text, use.Range.Start);
                string type;
                var modifiers = use.IsDeclaration ? Declaration : 0;
                if (!use.IsLocal && styles[use.Range.Start] == Style.Type) type = "type";
                else if (use.IsLocal) type = use.IsParameter ? "parameter" : isCall && !use.IsDeclaration ? "function" : "variable";
                else (type, modifiers) = KindOfGlobal(text, definitions, file, use.Name, isCall, modifiers);
                tokens.Add(new Token(use.Range.Start, use.Range.End, type, modifiers));
                covered.Add(use.Range.Start);
                // What follows an alias and a dot is a member of its type.
                if (type == "type" && use.Range.End < text.Length && text[use.Range.End] == '.')
                {
                    var end = use.Range.End + 1;
                    while (end < text.Length && !Highlighter.EndsName(text, end) && text[end] is not ('<' or '>' or ',')) end++;
                    if (end > use.Range.End + 1)
                    {
                        tokens.Add(new Token(use.Range.End + 1, end, isCall ? "function" : "property", 0));
                        covered.Add(use.Range.End + 1);
                    }
                }
            }

            // The words that start the clauses of a host's forms.
            foreach (var clause in resolver.ClauseWords)
            {
                tokens.Add(new Token(clause.Start, clause.End, "keyword", 0));
                covered.Add(clause.Start);
            }
        }

        AddMemberTokens(text, Syntax.Of(text).Top, tokens, covered);
        for (var i = 0; i < text.Length;)
        {
            var style = styles[i];
            var end = i + 1;
            while (end < text.Length && styles[end] == style && !(style is Style.Constant or Style.Number or Style.Keyword && char.IsWhiteSpace(text[end]))) end++;
            var type = style switch
            {
                Style.Comment => "comment",
                Style.Text => "string",
                Style.Number => "number",
                Style.Keyword => "property",
                Style.Constant => "keyword",
                Style.Type => "type",
                // Nothing is known of the names in a form that does not parse, so a head is guessed to be a function.
                Style.Head when half.IsBrokenAt(i) => "function",
                _ => null
            };
            if (type is not null && !covered.Contains(i)) tokens.Add(new Token(i, end, type, 0));
            i = end;
        }

        tokens.Sort((a, b) => a.Start.CompareTo(b.Start));
        return tokens;
    }

    // A .NET name written Type:Member is a type and then a member: a function if it is called, else a property.
    private static void AddMemberTokens(string text, List<Node> nodes, List<Token> tokens, HashSet<int> covered)
    {
        foreach (var node in nodes)
        {
            if (node.IsContainer) AddMemberTokens(text, node.Children, tokens, covered);
            if (node.Kind != NodeKind.Atom) continue;
            var colon = text.IndexOf(':', node.Start, node.End - node.Start);
            if (colon <= node.Start || colon >= node.End - 1 || !char.IsLetter(text[node.Start]) || covered.Contains(colon + 1)) continue;
            // An alias before the colon has been told already.
            if (!covered.Contains(node.Start)) tokens.Add(new Token(node.Start, colon, "type", 0));
            tokens.Add(new Token(colon + 1, node.End, IsHead(text, node.Start) ? "function" : "property", 0));
            covered.Add(node.Start);
            covered.Add(colon + 1);
        }
    }

    // Whether a name is at the front of a list, so is being called.
    private static bool IsHead(string text, int start)
    {
        var i = start - 1;
        while (i >= 0 && char.IsWhiteSpace(text[i])) i--;
        return i >= 0 && text[i] == '(';
    }

    private (string Type, int Modifiers) KindOfGlobal(string text, IReadOnlyList<Definition> definitions, FileInfo? file, string name, bool isCall, int modifiers)
    {
        if (definitions.FirstOrDefault(d => d.Name == name && d.SymbolKind != 6) is { } own) return (TypeOf(own), modifiers);
        if (file is not null && _crossFile.OriginOf(file, name) is { } origin
            && origin.File.Definitions.FirstOrDefault(d => d.Name == origin.Name && d.SymbolKind != 6) is { } imported)
            return (TypeOf(imported), modifiers);
        if (Evaluator.Describe(name) is var (kind, _))
            return kind switch
            {
                "special-form" => ("keyword", modifiers),
                "macro" => ("macro", modifiers | DefaultLibrary),
                "function" or "generic" => ("function", modifiers | DefaultLibrary),
                "protocol" or "record-type" or "type-alias" or "built-in-type" => ("type", modifiers | DefaultLibrary),
                _ => ("variable", modifiers | DefaultLibrary)
            };
        if (BuiltinType.Names.Contains(name)) return ("type", modifiers | DefaultLibrary);
        return (isCall ? "function" : "variable", modifiers);
    }

    private static string TypeOf(Definition definition) => definition.Form == "defmacro"
        ? "macro"
        : definition.SymbolKind switch { 5 or 11 or 23 => "type", 13 => "variable", _ => "function" };
}
