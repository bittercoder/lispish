namespace Lispish.Rewrite.Tests;

// Finds [ ] vectors, the ~ ~@ and @ prefixes, \a characters and #() functions, which the rewrite tool's reader does
// not know.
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
            else if (c == '#' && next == '|') (i, atStart) = (Scanning.EndOfBlockComment(text, i) - 1, true);
            // In Common Lisp code #() is a vector, which the reader does know.
            else if (c == '#' && next == '(' && !text.Contains("lispish.common-lisp", StringComparison.Ordinal)) return true;
            else if (c == '"')
            {
                for (i++; i < text.Length && text[i] != '"'; i++)
                    if (text[i] == '\\') i++;
                atStart = true;
            }
            else if (atStart && Scanning.CharacterPrefix(text.AsSpan(i)) == 2) (i, atStart) = (i + 2, false);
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
}
