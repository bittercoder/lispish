namespace Lispish;

/// <summary>
/// Finds the syntax that the formatter does not know yet: [ ] vectors, the ~ ~@ and @ prefixes, and \a characters. It
/// would take the bracket of \( to be a real one, or part a prefix from what it applies to.
/// </summary>
internal static class NewerSyntax
{
    public static bool IsIn(string text)
    {
        var atStart = true; // of a token
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (c == ';')
            {
                while (i + 1 < text.Length && text[i + 1] != '\n') i++;
                atStart = true;
            }
            else if (c == '#' && next == '|') (i, atStart) = (EndOfBlockComment(text, i) - 1, true);
            else if (c == '"')
            {
                for (i++; i < text.Length && text[i] != '"'; i++)
                    if (text[i] == '\\') i++;
                atStart = true;
            }
            else if (atStart && c == '#' && next == '\\') (i, atStart) = (i + 2, false);
            else if (c == '[')
            {
                if (atStart || Parser.ArraySuffix(text.AsSpan(i)) is var suffix && suffix == 0) return true;
                i += suffix - 1;
            }
            else if (c == ']' || atStart && c is '~' or '@' or '\\') return true;
            else if (atStart && c == ',' && next == '@') i++;
            else atStart = char.IsWhiteSpace(c) || c is '(' or ')' or '{' or '}' or '\'' or '`' or ',';
        }

        return false;
    }

    private static int EndOfBlockComment(string text, int i)
    {
        var depth = 0;
        while (i + 1 < text.Length)
        {
            if (text[i] == '#' && text[i + 1] == '|') (depth, i) = (depth + 1, i + 2);
            else if (text[i] == '|' && text[i + 1] == '#')
            {
                (depth, i) = (depth - 1, i + 2);
                if (depth == 0) return i;
            }
            else i++;
        }

        return text.Length;
    }
}
