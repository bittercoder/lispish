namespace Lispish.Site;

/// <summary>The icons of the navigation and the documentation's home page, by the names that nav.txt gives them.</summary>
internal static class NavIcons
{
    private static readonly Dictionary<string, string> Paths = new(StringComparer.Ordinal)
    {
        ["intro"] = "<path d=\"M3.5 11 12 4l8.5 7\"/><path d=\"M5.5 9.5V20h13V9.5\"/><path d=\"M10 20v-5h4v5\"/>",
        ["docs"] = "<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M15.5 8.5l-2 5-5 2 2-5Z\"/>",
        ["learn"] = "<path d=\"M12 6.5C10 4.8 7 4.5 3 5v13c4-.5 7-.2 9 1.5 2-1.7 5-2 9-1.5V5c-4-.5-7-.2-9 1.5Z\"/><path d=\"M12 6.5v13\"/>",
        ["lang"] = "<path d=\"M7 3.5C3 8 3 16 7 20.5\"/><path d=\"M17 3.5c4 4.5 4 12.5 0 17\"/><path d=\"M9.5 7.5c3 0 2.5 7 5.5 9\"/><path d=\"M12.3 11.5 9 16.5\"/>",
        ["net"] = "<rect x=\"3\" y=\"3\" width=\"8\" height=\"8\" rx=\"1.5\"/><rect x=\"13\" y=\"13\" width=\"8\" height=\"8\" rx=\"1.5\"/><path d=\"M11 7h4.5A1.5 1.5 0 0 1 17 8.5V13\"/><path d=\"M13 17H8.5A1.5 1.5 0 0 1 7 15.5V11\"/>",
        ["conc"] = "<circle cx=\"5\" cy=\"12\" r=\"2.2\"/><circle cx=\"19\" cy=\"6\" r=\"2.2\"/><circle cx=\"19\" cy=\"18\" r=\"2.2\"/><path d=\"M7.2 12h2.3c3 0 3.5-6 7.3-6\"/><path d=\"M9.5 12c3 0 3.5 6 7.3 6\"/>",
        ["data"] = "<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2\"/><path d=\"M3 9.5h18\"/><path d=\"M9 9.5V20\"/><path d=\"M12.5 17v-2.5\"/><path d=\"M15.5 17v-4.5\"/><path d=\"M18 17v-1.5\"/>",
        ["tools"] = "<path d=\"M14.5 6.5a4.5 4.5 0 0 0-6 5.5l-5 5a2.1 2.1 0 0 0 3 3l5-5a4.5 4.5 0 0 0 5.5-6l-2.8 2.8-2.5-.5-.5-2.5Z\"/>",
        ["from"] = "<path d=\"M13 4h5.5A1.5 1.5 0 0 1 20 5.5v13a1.5 1.5 0 0 1-1.5 1.5H13\"/><path d=\"M3 12h11\"/><path d=\"m10.5 8 4 4-4 4\"/>",
        ["ref"] = "<path d=\"M6 3h12a1 1 0 0 1 1 1v17H7a2 2 0 0 1-2-2V4a1 1 0 0 1 1-1Z\"/><path d=\"M5 19a2 2 0 0 1 2-2h12\"/><path d=\"M9 3v8l2.5-2 2.5 2V3\"/>"
    };

    public static IEnumerable<string> Names => Paths.Keys;

    public static bool Has(string name) => Paths.ContainsKey(name);

    public static string Svg(string name) =>
        $"<svg class=\"navicon\" viewBox=\"0 0 24 24\" aria-hidden=\"true\">{Paths[name]}</svg>";
}
