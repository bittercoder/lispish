namespace Lispish;

// The line for a method: one that definterface declares, or one that a class takes from a clause.
public sealed partial class SignatureHelper
{
    private SignatureLine? MemberLine(string text, Node list, int cursor)
    {
        if (list is not { Head: { } head, Parent: { } body }) return null;
        var name = head.TextIn(text);
        if (name.StartsWith(':')) return null;
        var isMember = FormHelp.MemberForm(text, list) is not null;
        if (body.Head is { } outer && outer.TextIn(text) == "definterface" && body.Children.IndexOf(list) >= 2)
            return isMember ? null : Declared(text, list, name, cursor);
        // (method Name [this ...] ...) says the name after the word.
        return isMember && name != "method" ? null : Completer.InheritedSignature(text, list, cursor);
    }

    private static SignatureLine Declared(string text, Node list, string name, int cursor)
    {
        var parameters = list.Children.ElementAtOrDefault(1);
        var type = list.Children.ElementAtOrDefault(2);
        var active = cursor <= list.Children[0].End ? -1
            : parameters is null || cursor <= parameters.End ? 0
            : type is null || cursor <= type.End ? 1
            : 2;
        return Line(name, ["[this parameter...]", "ReturnType", "[body...]"], active) with
        {
            Hint = "The return type has to be written. A body after it is what a class gets by leaving the method out.",
            Start = list.Start
        };
    }
}
