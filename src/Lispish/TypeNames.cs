namespace Lispish;

/// <summary>How generic .NET type names, such as <c>Dictionary&lt;System.String,System.Int32&gt;</c>, are written.</summary>
internal static class TypeNames
{
    // The .NET name of Task, which a program writes without importing it.
    public const string Task = "System.Threading.Tasks.Task";

    /// <summary>
    /// Whether the comma at a position is part of a type name, rather than meaning unquote. It is when it lies in a
    /// <c>&lt;...&gt;</c> that follows a name, is closed, and has no spaces in it.
    /// </summary>
    public static bool IsGenericComma(ReadOnlySpan<char> text, int comma)
    {
        if (text[comma] != ',') return false;

        // Back to the bracket that is open here.
        var open = comma - 1;
        for (var depth = 0; open >= 0 && IsNamePart(text[open]); open--)
        {
            if (text[open] == '>') depth++;
            else if (text[open] == '<' && depth-- == 0) break;
        }

        if (open <= 0 || text[open] != '<' || !char.IsLetterOrDigit(text[open - 1])) return false;

        // On to where it is closed.
        for (int i = comma, depth = 1; i < text.Length && IsNamePart(text[i]); i++)
        {
            if (text[i] == '<') depth++;
            else if (text[i] == '>' && --depth == 0) return true;
        }

        return false;
    }

    /// <summary>
    /// Splits a name with type arguments into the definition's name, such as <c>Dictionary&lt;,&gt;</c>, and the
    /// arguments. False for any other name, including a definition's own.
    /// </summary>
    public static bool TrySplitGeneric(string name, out string definition, out IReadOnlyList<string> arguments)
    {
        definition = "";
        arguments = [];
        var open = name.IndexOf('<');
        if (open <= 0 || !name.EndsWith('>')) return false;

        var found = new List<string>();
        var (depth, start) = (0, open + 1);
        for (var i = open + 1; i < name.Length - 1; i++)
        {
            if (name[i] == '<') depth++;
            else if (name[i] == '>') depth--;
            else if (name[i] == ',' && depth == 0)
            {
                found.Add(name[start..i]);
                start = i + 1;
            }
        }

        found.Add(name[start..^1]);
        if (found.Any(a => a.Length == 0)) return false;

        definition = $"{name[..open]}<{new string(',', found.Count - 1)}>";
        arguments = found;
        return true;
    }

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c is '.' or '_' or '+' or ',' or '<' or '>' or '[' or ']';

    // The .NET type that keys, values or items of one of Lispish's types are held as, or null where none holds just those.
    // Integer is long, as it is as a type argument.
    public static Type? Carrying(string name) => name == "Integer" ? typeof(long)
        : BuiltInType.Converted(name)
          ?? (BuiltInType.Named(name)?.Carrier is { } carrier && typeof(SExprBase).IsAssignableFrom(carrier) ? carrier : null);

    // The type that a symbol names, or null if it is an ordinary expression: one that names no type, or that the program
    // has bound. The functions that convert numbers, such as int, leave their names meaning the types.
    internal static Type? Written(SExprBase written, Environment env) =>
        written is Symbol { Package: null } name
        && (!(name.Home ?? env).TryLookup(name.Name, out var bound) || bound is BuiltinFunction)
            ? DotNet.TryFindType(Evaluator.ExpandTypeName(name, env), out var type) ? type : Carrying(name.Name)
            : null;
}
