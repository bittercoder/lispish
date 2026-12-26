using System.Text.RegularExpressions;

namespace Lispish;

// A native form's signature is written by hand, and editors and errors show it, so it is held to what the parts say.
internal static partial class NativeSignature
{
    private const string AnyWord = "*"; // what follows an option's keyword, which the parts do not name

    public static void RequireAgreement(NativeForm form)
    {
        var expected = new System.Collections.Generic.List<string> { "(", form.Name };
        foreach (var part in form.Parts) Tokens(part, expected);
        expected.Add(")");
        var written = Token().Matches(form.Signature).Select(m => m.Value).ToList();
        var agrees = written.Count == expected.Count
            && written.Zip(expected).All(t => t.First == t.Second
                || t.Second == AnyWord && t.First is not ("(" or ")" or "[" or "]" or "..."));
        FormFaults.Require(agrees, "the signature does not agree with the parts, which are written {0}",
            Join(expected));
    }

    /// <summary>How one part is written in a signature.</summary>
    public static string Render(FormPart part)
    {
        var tokens = new System.Collections.Generic.List<string>();
        Tokens(part, tokens);
        return Join(tokens);
    }

    private static void Tokens(FormPart part, System.Collections.Generic.List<string> into)
    {
        if (part.Optional) into.Add("[");
        if (part.Placement == PartPlacement.Option) into.AddRange([part.Name, part.Shown ?? AnyWord]);
        else if (part.Parts is not { } inside) into.Add(part.Name);
        else
        {
            into.Add(part.Bracketed ? "[" : "(");
            if (part.Placement == PartPlacement.Clause) into.Add(part.Name);
            foreach (var one in inside) Tokens(one, into);
            if (part.StartsAgain) into.Add("...");
            into.Add(part.Bracketed ? "]" : ")");
        }

        if (part.Repeats) into.Add("...");
        if (part.Optional) into.Add("]");
    }

    private static string Join(System.Collections.Generic.List<string> tokens) =>
        string.Join(' ', tokens.Select(t => t == AnyWord ? "value" : t))
            .Replace("( ", "(").Replace(" )", ")").Replace("[ ", "[").Replace(" ]", "]").Replace(" ...", "...");

    [GeneratedRegex(@"\.\.\.|[()\[\]]|(?:(?!\.\.\.)[^\s()\[\]])+")]
    private static partial Regex Token();
}
