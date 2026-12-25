namespace Lispish;

/// <summary>Where a list is, which decides what its head means.</summary>
/// <remarks>
/// <see cref="Binding"/> is a list of names, <see cref="Pairs"/> of names each with a value, which is code; everything inside <see cref="Quoted"/> is data.
/// </remarks>
internal enum Context { Code, Binding, Pairs, Quoted, Member, Endpoint }

/// <summary>How one list is laid out.</summary>
/// <param name="Head">The symbol or keyword it starts with, if it starts with one.</param>
/// <param name="Body">
/// For a form with a body, how many arguments come before it. Null for a call, whose arguments line up.
/// </param>
internal readonly record struct FormStyle(string? Head, int? Body, Context Context)
{
    public bool IsData => Context is Context.Binding or Context.Pairs or Context.Quoted || Head is null;

    /// <summary>Whether a line that is too long may be broken before the item at an index.</summary>
    public bool CanBreakBefore(int index)
    {
        if (index == 0) return false;
        if (Context == Context.Pairs) return index % 2 == 0;
        if (IsData) return true;
        if (Body is { } body) return index > body;
        return Head switch
        {
            "cond" => index > 1 && index % 2 == 1,
            _ => index > 1
        };
    }

    /// <summary>
    /// Whether a call's first argument may be put on the line after its head, when there is no room to line up there.
    /// </summary>
    public bool CanMoveFirstArgument => !IsData && Body is null && Head is not ("if" or "cond" or "and" or "or");

    /// <summary>The context of the item at an index.</summary>
    public Context ContextOf(int index)
    {
        if (Context == Context.Quoted) return Context.Quoted;
        if (Context is Context.Binding or Context.Pairs) return Context.Code;
        return Head switch
        {
            "let" or "if-let" or "when-let" when index == 1 => Context.Pairs,
            "define" or "define-async" or "defmacro" or "doseq" or "dotimes"
                or "lambda" or "async-lambda" or "=>" when index == 1 => Context.Binding,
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
    // How many arguments each form has before its body.
    private static readonly Dictionary<string, int> Bodies = new()
    {
        ["define"] = 1, ["define-async"] = 1, ["defmacro"] = 2, ["defgeneric"] = 2, ["defmethod"] = 2,
        ["lambda"] = 1, ["async-lambda"] = 1, ["=>"] = 1,
        ["let"] = 1, ["if-let"] = 1, ["when-let"] = 1, ["when"] = 1, ["unless"] = 1,
        ["doseq"] = 1, ["dotimes"] = 1, ["using"] = 1, ["case"] = 1, ["match"] = 1,
        ["do"] = 0, ["try"] = 0, ["finally"] = 0, ["catch"] = 2,
        ["module"] = 1, ["defclass"] = 1, ["definterface"] = 1, ["defexception"] = 1, ["defrecord"] = 1, ["defunion"] = 1, ["defserver"] = 1, ["flow"] = 1, ["pipeline"] = 1,
        ["method"] = 3, ["static"] = 3, ["constructor"] = 1,
        ["defprotocol"] = 1, ["extend-type"] = 1, ["defendpoints"] = 1, ["reify"] = 0, ["receive"] = 0, ["after"] = 1,
        [":implements"] = 1, [":extends"] = 1,
    };

    // The arguments of the file's own macros that have a body.
    private readonly Dictionary<string, int> _macros = [];

    public static FormStyles Of(List<SyntaxNode> nodes)
    {
        var styles = new FormStyles();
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

    private static List<SyntaxNode> Code(SyntaxNode list) =>
        list.Children.Where(n => n.Type is not (SyntaxNode.Kind.LineComment or SyntaxNode.Kind.BlockComment)).ToList();

    public FormStyle For(SyntaxNode list, Context context)
    {
        var first = list.Children.FirstOrDefault(
            n => n.Type is not (SyntaxNode.Kind.LineComment or SyntaxNode.Kind.BlockComment));
        var head = first is { Type: SyntaxNode.Kind.Atom } && IsName(first.Text) ? first.Text : null;
        if (head is null || context is Context.Binding or Context.Pairs or Context.Quoted) return new FormStyle(head, null, context);

        // The form of project.lsp, told from a function of that name by the clause that each project has.
        if (head == "project" && context == Context.Code && list.Children.Any(c => c.Type == SyntaxNode.Kind.List
                && c.Children.FirstOrDefault() is { Text: ":lispish" }))
            return new FormStyle(head, 1, context);

        int? body = context switch
        {
            Context.Member when !head.StartsWith(':') => head switch
            {
                "method" or "static" => 3,
                "property" or "event" => 2,
                _ => 1
            },
            Context.Endpoint when !head.StartsWith(':') => 3,
            _ => _macros.TryGetValue(head, out var own) ? own
                : Bodies.TryGetValue(head, out var known) ? known
                : head.StartsWith("def", StringComparison.Ordinal) || head.StartsWith("with-", StringComparison.Ordinal) ? 1
                : null
        };
        return new FormStyle(head, body, context);
    }

    private static bool IsName(string token) =>
        token[0] != '"' && !char.IsAsciiDigit(token[0]) && !token.StartsWith("#\\", StringComparison.Ordinal);
}
