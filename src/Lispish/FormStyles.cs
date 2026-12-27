namespace Lispish;

/// <summary>Where a list is, which decides what its head means.</summary>
/// <remarks>
/// <see cref="Binding"/> is a list of names, <see cref="Pairs"/> of names each with a value, which is code; everything inside <see cref="Quoted"/> is data.
/// </remarks>
internal enum Context { Code, Binding, Pairs, Quoted, Member, Endpoint }

/// <summary>How the arguments of a special form are broken over lines, where that is not as those of a call are.</summary>
internal enum FormLayout
{
    Call,

    /// The first argument stays on the line of the head, as it is what the rest are chosen by.
    Choice,

    /// Arguments are two by two, as a test and its result, and the first stays on the line of the head.
    Pairs,

    /// Written over several lines however short it is, where code is shown.
    Block
}

/// <summary>How one list is laid out.</summary>
/// <param name="Head">The symbol or keyword it starts with, if it starts with one.</param>
/// <param name="Body">
/// For a form with a body, how many arguments come before it. Null for a call, whose arguments line up.
/// </param>
/// <param name="Shape">What the head says of its own parts, where it is a special form.</param>
/// <param name="Every">In <see cref="Context.Pairs"/>, how many items are written each time round.</param>
internal readonly record struct FormStyle(string? Head, int? Body, Context Context, FormShape? Shape = null, int Every = 2)
{
    public FormLayout Layout => Shape?.Layout ?? FormLayout.Call;

    public bool IsData => Context is Context.Binding or Context.Pairs or Context.Quoted || Head is null;

    /// <summary>Whether a line that is too long may be broken before the item at an index.</summary>
    public bool CanBreakBefore(int index)
    {
        if (index == 0) return false;
        if (Context == Context.Pairs) return index % Every == 0;
        if (IsData) return true;
        if (Body is { } body) return index > body;
        return Layout == FormLayout.Pairs ? index > 1 && index % 2 == 1 : index > 1;
    }

    /// <summary>
    /// Whether a call's first argument may be put on the line after its head, when there is no room to line up there.
    /// </summary>
    public bool CanMoveFirstArgument => !IsData && Body is null && Layout is not (FormLayout.Choice or FormLayout.Pairs);

    /// <summary>The context of the item at an index, given the part of a form that it is, if it is known.</summary>
    public Context ContextOf(int index, FormPart? part = null)
    {
        if (Context == Context.Quoted) return Context.Quoted;
        if (Context is Context.Binding or Context.Pairs) return Context.Code;
        // Those that are known by name keep their layout, whether or not they declare a shape.
        if (index == 1)
            switch (Head)
            {
                case "if-let" or "when-let": return Context.Pairs;
                case "define-async" or "doseq" or "for" or "loop" or "dotimes" or "=>" or "fn" or "fn-async": return Context.Binding;
            }

        // A list of names, or of names and values, is told by the part.
        if (part is { Special: PartSpecial.NameList }) return Context.Binding;
        if (part is { PassesOnBinds: true }) return part.StartsAgain ? Context.Pairs : Context.Binding;
        return Head switch
        {
            "defclass" or "definterface" or "reify" when index > 0 => Context.Member,
            ":implements" or ":extends" or "property" or "event" when index > 1 => Context.Member,
            "defendpoints" when index > 1 => Context.Endpoint,
            // A member's parameters.
            _ when Context is Context.Member or Context.Endpoint && Body is { } body && index <= body => Context.Binding,
            _ => Context.Code
        };
    }
}

internal sealed class FormStyles
{
    // How many arguments come before the body of each macro, and of each member written in a class. The special forms
    // say it of themselves.
    private static readonly Dictionary<string, int> Bodies = new()
    {
        ["define-async"] = 1, ["=>"] = 1, ["fn"] = 1, ["fn-async"] = 1, ["defn"] = 2, ["defn-async"] = 2, ["if-let"] = 1, ["when-let"] = 1, ["when"] = 1,
        ["unless"] = 1, ["doseq"] = 1, ["for"] = 1, ["loop"] = 1, ["dotimes"] = 1, ["case"] = 1, ["match"] = 1, ["defunion"] = 1,
        ["defserver"] = 1, ["flow"] = 1, ["pipeline"] = 1, ["method"] = 3, ["static"] = 3, ["constructor"] = 1,
        ["extend-type"] = 1, ["defendpoints"] = 1, ["receive"] = 0, ["after"] = 1, [":implements"] = 1,
        [":extends"] = 1,
    };

    /// <summary>How many arguments come before the body of a macro or member that is known by name, or null.</summary>
    public static int? BodyOfNamed(string head) => Bodies.TryGetValue(head, out var known) ? known : null;

    // The arguments of the file's own macros that have a body.
    private readonly Dictionary<string, int> _macros = [];

    // The forms as the file sees them.
    private readonly FormsInText _forms;

    private FormStyles(FormRegistry forms, string text)
    {
        _forms = FormsInText.Of(text, forms);
    }

    public static FormStyles Of(List<SyntaxNode> nodes, FormRegistry forms, string text)
    {
        var styles = new FormStyles(forms, text);
        foreach (var node in nodes) styles.Learn(node);
        return styles;
    }

    // (defmacro name (parameter... & body) ...)
    private void Learn(SyntaxNode node)
    {
        if (node.Type != SyntaxNode.Kind.List) return;
        var items = Code(node);
        if (items is [{ Text: "defmacro" }, { Type: SyntaxNode.Kind.Atom } name, { Type: SyntaxNode.Kind.List } parameters, ..])
        {
            var names = Code(parameters);
            if (names is [.., { Text: "&" }, { Text: "body" }]) _macros[name.Text] = names.Count - 2;
        }

        foreach (var item in items) Learn(item);
    }

    private static bool IsCode(SyntaxNode node) =>
        node.Type is not (SyntaxNode.Kind.LineComment or SyntaxNode.Kind.BlockComment);

    private static List<SyntaxNode> Code(SyntaxNode list) => list.Children.Where(IsCode).ToList();

    /// <summary>The special form that a head names here, unless the file defines the name as its own.</summary>
    private Evaluator.SpecialForm? FormOf(string? head) => head is null ? null : _forms.Find(head);

    /// <summary>
    /// The part of a form that each item of a list is, comments aside, where the list is a special form or a group or
    /// clause of one, which the part it is says; null where nothing says.
    /// </summary>
    public FormPart?[]? PartsOf(SyntaxNode list, FormStyle style, FormPart? within)
    {
        if (style.Context == Context.Quoted) return null;
        var items = Code(list);
        PartMatcher matcher;
        int from;
        if (within?.Parts is not null) (matcher, from) = PartMatcher.ForGroup(within);
        else if (style is { Context: Context.Code, Shape: { } shape })
            (matcher, from) = (PartMatcher.ForForm(shape.PartsFor(items.Count > 1 && items[1].IsParenthesised)), 1);
        else return null;

        var found = new FormPart?[items.Count];
        for (var i = from; i < items.Count; i++)
        {
            var item = items[i];
            var keyword = item.Type == SyntaxNode.Kind.Atom && item.Text.StartsWith(':') ? item.Text : null;
            var head = item.IsParenthesised && item.Children.FirstOrDefault(IsCode) is { Type: SyntaxNode.Kind.Atom } first
                ? first.Text
                : null;
            found[i] = matcher.Next(keyword, head);
        }

        return found;
    }

    public FormStyle For(SyntaxNode list, Context context, FormPart? part = null)
    {
        // A map breaks between one entry and the next; a set or a vector anywhere.
        if (list.Text == "{" && context != Context.Quoted) return new FormStyle(null, null, Context.Pairs);
        var first = list.IsParenthesised ? list.Children.FirstOrDefault(IsCode) : null;
        var head = first is { Type: SyntaxNode.Kind.Atom } && IsName(first.Text) ? first.Text : null;
        // A list in which the same parts are written over and over breaks between one time round and the next.
        if (context != Context.Quoted && part is { StartsAgain: true, Repeats: false, Parts: { Count: > 1 } each }
            && each.All(p => p is { Positional: true, Optional: false, Repeats: false }))
            return new FormStyle(head, null, Context.Pairs, Every: each.Count);

        if (head is null || context is Context.Binding or Context.Pairs or Context.Quoted) return new FormStyle(head, null, context);

        // The form of project.lsp, told from a function of that name by the clause that each project has.
        if (head == "project" && context == Context.Code && list.Children.Any(c => c.Type == SyntaxNode.Kind.List
                && c.Children.FirstOrDefault() is { Text: ":lispish" }))
            return new FormStyle(head, 1, context);

        var form = FormOf(head);
        var shape = form?.Described;
        var declared = form is { FromMacro: true };
        int? body = context switch
        {
            Context.Member when !head.StartsWith(':') => head switch
            {
                "method" or "static" => 3,
                "property" or "event" => 2,
                _ => 1
            },
            Context.Endpoint when !head.StartsWith(':') => 3,
            // A docstring, or parameters on a line of their own, go where the body does.
            _ when DefinitionHeads.IsDefn(head) => Code(list) is [_, _, var third, _, ..]
                && (third.Text.StartsWith('"') || third.Breaks > 0) ? 1 : 2,
            // A clause of a form has the body that its own parts say, where they do.
            _ when part is { Placement: PartPlacement.Clause }
                && FormShape.BodyOf(part.Parts) is { } ofClause => ofClause,
            // A declared shape says where the body is. Where it says of none, the file's own macro still has the body
            // that its parameters end with.
            _ => (declared ? shape!.Body : null)
                ?? (_macros.TryGetValue(head, out var own) ? own : (int?)null)
                ?? shape?.Body
                ?? ((shape is null || declared) ? BodyOfNamed(head) : null)
                ?? (head.StartsWith("def", StringComparison.Ordinal) || head.StartsWith("with-", StringComparison.Ordinal)
                    ? 1
                    : null)
        };
        return new FormStyle(head, body, context, shape);
    }

    private static bool IsName(string token) =>
        token[0] != '"' && !char.IsAsciiDigit(token[0]) && Scanning.CharacterPrefix(token) == 0;
}
