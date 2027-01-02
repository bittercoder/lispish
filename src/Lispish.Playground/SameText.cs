namespace Lispish.Playground;

// An editor asks several things of one version of a program, and a host such as a browser gives a new string each time.
// What is read of a text is kept against the string itself, so the same one is used for as long as the text is the same.
internal sealed class SameText
{
    private string _last = "";

    public string Of(string text) => text == _last ? _last : _last = text;
}
