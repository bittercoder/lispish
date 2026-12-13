using System.Text;

namespace Lispish;

/// <summary>Writes code over several lines, indented as it would be by hand, where it would be too long for one.</summary>
internal static class PrettyPrinter
{
    private const int Width = 60;

    public static string Print(SExprBase code)
    {
        var text = new StringBuilder();
        Write(text, code, 0);
        return text.ToString();
    }

    private static void Write(StringBuilder text, SExprBase code, int indent)
    {
        var flat = code.ToSyntax();
        if (code is not List { Count: > 1 } list || list.First is not Symbol head)
        {
            text.Append(flat);
            return;
        }

        // How many arguments stay on the first line, with the head. The rest are the body.
        var kept = head.Name switch
        {
            "let" or "lambda" or "async-lambda" or "define" or "define-async" or "defmacro" or "when" or "unless" => 1,
            _ => 0
        };

        // A let reads badly on one line, however short.
        if (head.Name != "let" && indent + flat.Length <= Width || head.Name is "quote" or "quasiquote" or "unquote")
        {
            text.Append(flat);
            return;
        }

        text.Append('(').Append(head.ToSyntax());
        var index = 0;
        foreach (var item in list.Rest)
        {
            if (index++ < kept)
            {
                text.Append(' ').Append(item.ToSyntax());
                continue;
            }

            text.Append('\n').Append(' ', indent + 2);
            Write(text, item, indent + 2);
        }

        text.Append(')');
    }
}
