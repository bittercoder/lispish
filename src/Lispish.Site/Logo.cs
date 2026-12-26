namespace Lispish.Site;

/// <summary>
/// The logo of brand/logo.svg, written into a page so that the styles can colour and move its parts. Each part that
/// moves is in a group of its own, which hovering moves, so that it does not start the drawing of the part again.
/// </summary>
internal static class Logo
{
    // What is inside the file's svg element, whose attributes a page gives for itself.
    private static readonly string Parts = Read();

    public static string Svg(bool hero = false) =>
        $"""<svg class="lispish-logo{(hero ? " logo-hero" : "")}" viewBox="0 0 380 120" width="95" height="30" role="img" aria-label="Lispish">""" +
        Parts + "</svg>";

    private static string Read()
    {
        using var file = new StreamReader(typeof(Logo).Assembly.GetManifestResourceStream("logo.svg")!);
        var svg = file.ReadToEnd();
        var start = svg.IndexOf('>') + 1;
        return svg[start..svg.LastIndexOf("</svg>", StringComparison.Ordinal)].Trim();
    }
}
