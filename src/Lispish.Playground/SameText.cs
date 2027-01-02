namespace Lispish.Playground;

// An editor asks several things of one version of a program, and a host such as a browser gives a new string each time.
// What is read of a text is kept against the string itself, so the same one is used for as long as the text is the same.
internal static class SameText
{
    private static string _last = "";

    public static string Of(string text)
    {
        var last = _last;
        return text == last ? last : _last = text;
    }
}
