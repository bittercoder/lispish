namespace Lispish;

/// <summary>How the call being written at the cursor is written: its signature, and which part the cursor is at.</summary>
/// <param name="Label">The signature, such as "(map f coll &amp; colls)".</param>
/// <param name="Parameters">Where each parameter is in the label, as a start and an end.</param>
/// <param name="Active">The parameter that the next argument is, or the last if that one takes the rest.</param>
/// <param name="Hint">What can be written next, where the signature leaves that to the words option and member; else null.</param>
public sealed record SignatureLine(string Label, IReadOnlyList<(int Start, int End)> Parameters, int Active, string? Hint = null);

/// <summary>Finds the signature of the call that the cursor is inside, in source that may well be unfinished.</summary>
public sealed class SignatureHelper(Evaluator evaluator)
{
    public SignatureLine? At(string text, int cursor)
    {
        // In the braces of a template, what is written is code.
        if (Completer.InTemplate(text, cursor) is { } code) return code.Length == 0 ? null : At(code, cursor);

        var syntax = Syntax.Of(text);
        if (syntax.InsideCommentOrString(cursor)) return null;
        var typing = cursor;
        while (typing > 0 && !Highlighter.EndsName(text, typing - 1)) typing--;
        var forms = evaluator.EditingForms;
        var locals = CompletionScope.Locals(text, syntax, cursor, typing, forms).Select(l => l.Name).ToHashSet();

        var seen = FormsInText.Of(text, forms, syntax);

        // The call is the innermost list that does not have the cursor on its name, and that is a call that is known.
        for (var list = syntax.ListAround(cursor); list is not null; list = list.Parent)
        {
            if (list.Children.Count == 0 || list.Children[0].Kind != NodeKind.Atom) return null;
            var head = list.Children[0];
            if (cursor <= head.End) continue;
            var name = text[head.Start..head.End];
            if (locals.Contains(name)) return null;

            var ways = seen.Find(name) is { FromMacro: true } macro ? Ways(MacroShape.Named(macro, name).Signature) : WaysOf(text, syntax, list, name);
            if (ways.Count == 0)
            {
                if (new Completer(evaluator).MethodsNamed(name, text, cursor, list) is { } method)
                {
                    var (lines, chosen) = DotNetLines(method, list, cursor);
                    return lines[chosen];
                }
                continue;
            }
            // Of two ways of writing a form, the one that fits has a list first if the first argument is one.
            var firstIsList = list.Children.Count > 1 && list.Children[1].Kind == NodeKind.List;
            var (written, parameters) = ways[Math.Max(0, ways.FindIndex(w => w.Parameters.Count > 0 && w.Parameters[0].StartsWith('(') == firstIsList))];
            var active = ActivePart(seen.Find(name)?.Described, text, list, cursor)
                ?? list.Children.Skip(1).Count(c => c.End < cursor);
            if (FormHelp.Repeats(parameters)) active = Math.Min(active, parameters.Count - 1);

            var label = "(" + string.Join(" ", new[] { written }.Concat(parameters)) + ")";
            var from = written.Length + 2;
            var ranges = new List<(int, int)>();
            foreach (var parameter in parameters)
            {
                ranges.Add((from, from + parameter.Length));
                from += parameter.Length + 1;
            }

            // In the body of a class, an interface or an object, what can be written is spelled out, once the name is past.
            var hint = FormHelp.Bodies.TryGetValue(Evaluator.Unprefixed(name), out var body) && active >= (Evaluator.Unprefixed(name) == "reify" ? 0 : 1) ? FormHelp.Hint(body) : null;
            return new SignatureLine(label, ranges, active, hint);
        }

        return null;
    }

    /// <summary>
    /// The parameter that is at the cursor in a form whose signature has one for each of its parts: the part that the
    /// item there is for, or that the next one would be. Null where counting what is written is all there is.
    /// </summary>
    internal static int? ActivePart(FormShape? shape, string text, Node call, int cursor)
    {
        if (shape is not { OneParameterPerPart: true, Parts: { Count: > 0 } parts }) return null;
        var matcher = PartMatcher.ForForm(parts);
        var at = 0;
        foreach (var item in call.Children.Skip(1))
        {
            var part = matcher.NextOf(text, item);
            at = IndexOf(parts, matcher.Option ?? part);
            if (item.End >= cursor) return at;
        }

        return IndexOf(parts, matcher.Next(null, null));

        // What is beyond the parts leaves the last one in use.
        static int IndexOf(IReadOnlyList<FormPart> parts, FormPart part)
        {
            for (var i = 0; i < parts.Count; i++)
                if (ReferenceEquals(parts[i], part))
                    return i;
            return parts.Count - 1;
        }
    }

    /// <summary>
    /// A call of a .NET method as a line for each overload, and which of them fits what has been written: the first with room
    /// for the argument being written, or else the one with most parameters. A method written .Member is shown with its dot.
    /// </summary>
    internal static (IReadOnlyList<SignatureLine> Lines, int Chosen) DotNetLines(
        (string Name, List<List<string>> Overloads, int Skip) method, Node call, int cursor)
    {
        var written = Math.Max(0, call.Children.Skip(1).Count(c => c.End < cursor) - method.Skip);
        var chosen = method.Overloads.FindIndex(o => o.Count > written || o.Count > 0 && o[^1].StartsWith("& "));
        if (chosen < 0) chosen = method.Overloads.Count - 1;

        var name = (method.Skip == 1 ? "." : "") + method.Name;
        var hint = method.Overloads.Count > 1 ? $"{method.Overloads.Count} overloads" : null;
        var lines = method.Overloads.Select(parameters =>
        {
            var from = name.Length + 2;
            var ranges = new List<(int, int)>();
            foreach (var parameter in parameters)
            {
                ranges.Add((from, from + parameter.Length));
                from += parameter.Length + 1;
            }

            var label = $"({name}{(parameters.Count > 0 ? " " : "")}{string.Join(" ", parameters)})";
            return new SignatureLine(label, ranges, Math.Min(written, Math.Max(parameters.Count - 1, 0)), hint);
        }).ToList();
        return (lines, chosen);
    }

    // The ways that the call is written: a form of a class body, what the text or the session defines, or a special form.
    private List<(string Name, List<string> Parameters)> WaysOf(string text, Syntax syntax, Node list, string name)
    {
        if (FormHelp.MemberForm(text, list) is { } member) return Ways(member.Signature);
        if (DefinedIn(text, syntax, name) is { } defined) return [defined];
        if (evaluator.Describe(name) is (_, { } signature)) return Ways(signature);
        return evaluator.FormOf(name) is { } form ? Ways(form.Signature) : [];
    }

    private static List<(string Name, List<string> Parameters)> Ways(string signature) => [.. FormHelp.Alternatives(signature).Select(FormHelp.Parse)];

    // The parameters of a function or macro that the text defines at its top level.
    private static (string Name, List<string> Parameters)? DefinedIn(string text, Syntax syntax, string name)
    {
        string Word(Node node) => text[node.Start..node.End];
        foreach (var form in syntax.Top.Where(n => n.Kind == NodeKind.List))
        {
            if (form.Children is not [{ Kind: NodeKind.Atom } head, var second, ..] || Evaluator.Unprefixed(Word(head)) is not ("define" or "define-async" or "defmacro" or "defpattern")) continue;
            Node? parameters = null;
            string? defined = null;
            if (second.Kind == NodeKind.List && second.Children is [{ Kind: NodeKind.Atom } first, ..])
            {
                (defined, parameters) = (Word(first), second);
            }
            else if (second.Kind == NodeKind.Atom && form.Children.Count > 2 && form.Children[2].Kind == NodeKind.List)
            {
                var third = form.Children[2];
                if (Evaluator.Unprefixed(Word(head)) is "define" or "define-async")
                    parameters = third.Children is [{ Kind: NodeKind.Atom } lambda, { Kind: NodeKind.List } written, ..] && Evaluator.Unprefixed(Word(lambda)) is "lambda" or "async-lambda" ? written : null;
                else parameters = third;
                defined = Word(second);
            }

            if (defined != name || parameters is null) continue;
            var words = parameters.Children.Skip(second.Kind == NodeKind.List ? 1 : 0).Select(Word).ToList();
            var joined = new List<string>();
            var rest = false;
            foreach (var word in words)
            {
                if (rest) joined[^1] += " " + word;
                else joined.Add(word);
                rest = word == "&" && !rest;
            }

            return (name, joined);
        }

        return null;
    }
}
