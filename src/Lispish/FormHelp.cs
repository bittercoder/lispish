namespace Lispish;

/// <summary>
/// How forms are written, as far as editing help goes. A special form's signature is the one in the evaluator's table,
/// which cannot be left out, so signature help and keyword completion for it follow from its being written there. The forms
/// that can be written inside <c>defclass</c>, <c>definterface</c> and <c>reify</c> are not special forms of their own, so
/// they are listed here, with the same two parts.
/// </summary>
internal static class FormHelp
{
    /// <summary>A form that is written inside a class body: its head, how it is written, and what it does.</summary>
    public sealed record Member(string Head, string Signature, string Doc, params string[] Types);

    private static readonly Member Property = new("property", "(property Name Type [get] [set] [accessor...])",
        "Declares a property. With only a name and a type it stores a value; accessors, written (get [this] body...) and (set [this value] body...), compute it.", "Type");
    private static readonly Member Field = new("field", "(field Name Type [:static])",
        "Declares a public field, which is read and set as a property is. With :static it belongs to the class, and is Class:Name.", "Type");
    private static readonly Member Constructor = new("constructor", "(constructor [this parameter...] [(:base argument...)] body...)",
        "Declares a constructor. (:base argument...), written before the body, gives the arguments to the base class's constructor.");
    private static readonly Member Method = new("method", "(method Name [this parameter...] ReturnType body...)",
        "Declares an instance method. The first parameter names the object, and each of the others is (name Type), or a name where :extends or :implements gives the type.", "ReturnType");
    private static readonly Member Static = new("static", "(static Name [parameter...] ReturnType body...)",
        "Declares a static method, which is called as Class:Name.", "ReturnType");
    private static readonly Member Event = new("event", "(event Name Type [(add [this handler] body...)] [(remove [this handler] body...)])",
        "Declares an event. Written with add and remove accessors, they decide what subscribing and unsubscribing do.", "Type");
    private static readonly Member Extends = new(":extends", "(:extends Base member...)", "Derives from a class, with the members that override or add to it.", "Base:class");
    private static readonly Member ExtendsInterface = new(":extends", "(:extends Interface...)", "Extends interfaces.", "Interface:interface");
    private static readonly Member Implements = new(":implements", "(:implements Interface member...)", "Implements an interface. The members inside take their types from it, so only their names are written.", "Interface:interface");
    private static readonly Member Attributes = new(":meta", "(:meta (Type argument... :Property value...))", "Puts .NET attributes on the class.");

    private static readonly Member[] InClass = [Constructor, Event, Field, Method, Property, Static, Attributes, Extends, Implements];
    private static readonly Member[] InInterface = [Event, Property, Static, Attributes, ExtendsInterface];
    private static readonly Member[] InReify = [Event, Method, Property, Attributes, Extends, Implements];
    private static readonly Member[] InMembers = [Method, Property, Implements];

    /// <summary>Every form that is written in a class body, by the form it is written in.</summary>
    public static IReadOnlyDictionary<string, Member[]> Bodies { get; } =
        new Dictionary<string, Member[]> { ["defclass"] = InClass, ["definterface"] = InInterface, ["reify"] = InReify };

    /// <summary>What can be written in a body, in words: the options, which are keywords, and then the members.</summary>
    public static string Hint(IEnumerable<Member> body)
    {
        var heads = body.Select(m => m.Head).Order(StringComparer.Ordinal).ToList();
        var options = heads.Where(h => h.StartsWith(':'));
        var members = heads.Where(h => !h.StartsWith(':'));
        return string.Join("; ", new[] { ("options", options), ("members", members) }.Where(g => g.Item2.Any()).Select(g => $"{g.Item1}: {string.Join(" ", g.Item2)}"));
    }

    /// <summary>The forms that can be written as a member of a list, or none if it is not a class body or a clause of one.</summary>
    public static IReadOnlyList<Member> MembersOf(string text, Node body)
    {
        if (body.Children is not [{ Kind: NodeKind.Atom } head, ..]) return [];
        var word = text[head.Start..head.End];
        if (Bodies.TryGetValue(word, out var found)) return found;
        // The members of a record or a union.
        if (word == ":members") return Around(text, body) is "defrecord" or "defunion" ? InMembers : [];
        // A base class clause takes the members of the class around it.
        return word == ":extends" && body.Parent is { Children: [{ Kind: NodeKind.Atom } outer, ..] } parent
            && text[outer.Start..outer.End] is "defclass" or "reify" ? Bodies[text[outer.Start..outer.End]] : [];
    }

    private static string? Around(string text, Node body) =>
        body.Parent is { Children: [{ Kind: NodeKind.Atom } head, ..] } ? text[head.Start..head.End] : null;

    /// <summary>The member form that a list is, if it is written in a class body.</summary>
    public static Member? MemberForm(string text, Node form)
    {
        if (form.Parent is not { } body || form is not { Head: { } head }) return null;
        var word = text[head.Start..head.End];
        return MembersOf(text, body).FirstOrDefault(m => m.Head == word);
    }

    /// <summary>The ways a form is written in a signature, such as "(define name expr) or (define (name parameter...) body...)".</summary>
    public static IReadOnlyList<string> Alternatives(string signature)
    {
        var found = new List<string>();
        var depth = 0;
        var from = 0;
        for (var i = 0; i < signature.Length; i++)
        {
            if (signature[i] == '(' && depth++ == 0) from = i;
            else if (signature[i] == ')' && --depth == 0) found.Add(signature[from..(i + 1)]);
        }

        return found;
    }

    /// <summary>The name of a written form and each of its parameters, with "&amp;" joined to the name after it.</summary>
    public static (string Name, List<string> Parameters) Parse(string written)
    {
        var words = new List<string>();
        var depth = 0;
        var from = 0;
        var inner = written[1..^1];
        for (var i = 0; i <= inner.Length; i++)
        {
            if (i < inner.Length && inner[i] is '(' or '[' or '{') depth++;
            else if (i < inner.Length && inner[i] is ')' or ']' or '}') depth--;
            if ((i == inner.Length || inner[i] == ' ' && depth == 0) && i > from) words.Add(inner[from..i]);
            if (i < inner.Length && inner[i] == ' ' && depth == 0) from = i + 1;
        }

        return (words.Count > 0 ? words[0] : "", WithoutKeyHolder(SignatureHelper.Join(words.Skip(1))));
    }

    // Takes out a "& options" that is followed by &key: it holds the named parameters, which are what a caller writes.
    private static List<string> WithoutKeyHolder(List<string> parameters)
    {
        var keys = parameters.IndexOf("&key");
        if (keys > 0 && parameters[keys - 1].StartsWith("& ", StringComparison.Ordinal)) parameters.RemoveAt(keys - 1);
        return parameters;
    }

    /// <summary>
    /// The parameters as a signature line shows them: each name after "&amp;key" is an option, such as [:port 80].
    /// </summary>
    public static List<string> ShownOptions(List<string> parameters)
    {
        var keys = parameters.IndexOf("&key");
        return keys < 0
            ? parameters
            : [.. WithoutKeyHolder([.. parameters]).TakeWhile(p => p != "&key"),
                .. parameters.Skip(keys + 1).Select(p => p is ['(', .. var withDefault, ')'] ? $"[:{withDefault}]" : $"[:{p} {p}]")];
    }

    /// <summary>The words that a parameter is written as when it looks like a type, for the test that holds each to being declared.</summary>
    public static bool LooksLikeAType(string parameter)
    {
        var word = parameter.EndsWith("...", StringComparison.Ordinal) ? parameter[..^3] : parameter;
        return word.EndsWith("Type", StringComparison.Ordinal) || word is "Base" or "Interface" or "type";
    }

    /// <summary>What a type that is written may be: any type, or only a class, or only an interface.</summary>
    public enum TypeKind { Any, Class, Interface }

    /// <summary>The name that a declared type parameter is for: a declaration is the name, or the name and ":class" or ":interface".</summary>
    public static string NameOf(string declared) => declared.Split(':')[0];

    /// <summary>What the parameter may be, if the form declares it to be written as a type, and otherwise null.</summary>
    public static TypeKind? TypeOf(string parameter, IReadOnlyCollection<string> declared)
    {
        var word = parameter.EndsWith("...", StringComparison.Ordinal) ? parameter[..^3] : parameter;
        var found = declared.FirstOrDefault(d => NameOf(d) == word);
        return found is null ? null : found.EndsWith(":class", StringComparison.Ordinal) ? TypeKind.Class
            : found.EndsWith(":interface", StringComparison.Ordinal) ? TypeKind.Interface : TypeKind.Any;
    }

    /// <summary>Whether a parameter of a signature is one that the form declares to be written as a type, so that only types are offered there.</summary>
    public static bool IsTypeParameter(string parameter, IReadOnlyCollection<string> declared) => TypeOf(parameter, declared) is not null;

    /// <summary>Whether the last parameter takes any number of arguments, so that it stays the one in use.</summary>
    public static bool Repeats(IReadOnlyList<string> parameters) =>
        parameters.Count > 0 && (parameters[^1].StartsWith('&') || parameters[^1].EndsWith("...", StringComparison.Ordinal));

    /// <summary>The keywords that a written form shows, such as :as and :refer in (require "path" [:as alias] [:refer (name...)]).</summary>
    public static IEnumerable<string> KeywordsIn(string signature)
    {
        var start = -1;
        for (var i = 0; i <= signature.Length; i++)
        {
            var word = i < signature.Length && (char.IsLetterOrDigit(signature[i]) || signature[i] is '-' or ':' or '?' or '!');
            if (word && start < 0) start = i;
            else if (!word && start >= 0)
            {
                if (signature[start] == ':' && i - start > 1 && !signature[start..i].Contains('|')) yield return signature[start..i];
                start = -1;
            }
        }
    }
}
