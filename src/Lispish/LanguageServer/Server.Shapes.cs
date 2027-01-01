using System.Text;

namespace Lispish.LanguageServer;

// Whether a shape that says types keeps them: its example fits them, and so does the code of a macro that is one
// template, with the declared types standing in for its parameters. Each is checked as code added to the document.
internal sealed partial class Server
{
    private void DishonestShapes(FileInfo file, string text, SourceLists lists, Report add)
    {
        Syntax? syntax = null;
        // An example's names stand for values that it does not make, and the function standing in for a template was not
        // written by anyone, so strict mode asks nothing of either.
        var asked = _asksNothingMore;
        _asksNothingMore = true;
        foreach (var definition in file.Definitions.Where(d => d is { Form: "defmacro", Broken: false }))
        {
            if (MacroShapes.In(text).GetValueOrDefault(definition.Name) is not { Typing: not null } shape
                || lists.At(definition.Start) is not { } form
                || (syntax ??= Syntax.Of(text)).Top.FirstOrDefault(n => n.Kind == NodeKind.List && n.Start == definition.Start) is not { } node
                || node.Children.Count < 2)
                continue;
            var name = new TextRange(node.Children[1].Start, node.Children[1].End);

            // The example is checked where it is written, with the rest of its macro blanked out and written again after.
            if (ExampleIn(text, node) is { } example)
            {
                var blanked = new StringBuilder(text);
                for (var i = node.Start; i < node.End; i++)
                    if ((i < example.Start || i >= example.End) && blanked[i] != '\n') blanked[i] = ' ';
                blanked.Append('\n').Append(text, node.Start, node.End - node.Start);
                foreach (var finding in TypeFindings(file, blanked.ToString())
                             .Where(f => f.Range.Start >= example.Start && f.Range.End <= example.End))
                    add(finding.Range, finding.Message, finding.Severity, finding.Code!, whole: () => finding.Whole);
            }

            if (Standing(definition.Name, shape, text, node) is not { } standing) continue;
            foreach (var finding in TypeFindings(file, $"{text}\n{standing}")
                         .Where(f => f.Range.Start > text.Length))
            {
                var message = $"the shape of {definition.Name} does not agree with its template: {Told(finding)}";
                add(name, message, Warning, "shape-contradicts", whole: () => new Diagnostic("Shape does not agree")
                {
                    Primary = new Label(((Symbol)form.Rest.First).Position, $"the shape of {definition.Name} is wrong here or its template is"),
                    Text = message,
                    Hint = "Change the type in the shape, or the template, so that they agree."
                });
            }
        }

        _asksNothingMore = asked;
    }

    // What a finding says where it is moved from the place that its other parts are of.
    private static string Told(Finding finding) => finding.Whole?.Text ?? (finding.Whole is { Expected: { } expected, ExpectedIntro: { } intro }
        ? $"{finding.Message}. {intro} {expected}"
        : finding.Message);

    // The call that a shape's (:example call) holds.
    private static Node? ExampleIn(string text, Node macro) =>
        macro.Children.FirstOrDefault(c => MacroShape.IsShapeDeclaration(text, c)) is { } declaration
            ? declaration.Children[1].Children
                .FirstOrDefault(c => c.Children is [var head, _] && text.AsSpan(head.Start, head.End - head.Start) is ":example")
                ?.Children[1]
            : null;

    // A function that does what a template does, whose parameters are declared to be what the shape says they give.
    private string? Standing(string name, Evaluator.SpecialForm shape, string text, Node macro)
    {
        if (TemplateOf(text, macro) is not { } template) return null;
        var names = template.Parameters.Append(template.Rest).OfType<string>().ToList();
        var call = $"({name} {string.Join(' ', names)})";
        var parameters = template.Parameters.Select((parameter, i) =>
            i < shape.Parts!.Count && shape.Typing!.Parts.GetValueOrDefault(shape.Parts[i]) is { Kind: PartTypeKind.Expr } said
            && !HasVariable(said.Type, shape.Typing)
                ? $"({parameter} :type {said.Type.ToSyntax()})"
                : parameter).ToList();
        if (template.Rest is { } rest) parameters.Add($"& {rest}");

        var body = new StringBuilder();
        Emit(template.Body, template, Syntax.Of(call).Top[0], call, Enumerable.Range(0, call.Length + 1).ToArray(),
            body, [], (source, from, to, _) => body.Append(source, from, to - from));
        var returns = shape.Typing!.Returns is { } result && !HasVariable(result, shape.Typing)
            ? $":returns {result.ToSyntax()} "
            : "";
        return $"(defn lispish-shape-check [{string.Join(' ', parameters)}] {returns}{body})";
    }

    private static bool HasVariable(SExprBase type, ShapeTyping typing) => ShapeTyping.Mentions(type, typing.Variables.Contains);

    // What the types refuse in a text made from a document.
    private List<Finding> TypeFindings(FileInfo file, string text)
    {
        var findings = new List<Finding>();
        if (Diagnostics.Of(text).Count > 0 || ResolverOf(file.Uri, text) is not { } resolver) return findings;
        var syntax = Syntax.Of(text);
        var uses = resolver.Uses.ToList();
        var byStart = uses.Where(u => u.Kind == UseKind.Code).GroupBy(u => u.Range.Start).ToDictionary(g => g.Key, g => g.First());
        var made = file with { Text = text, Definitions = Definitions.Find(text, FormsFor(file)) };
        var names = NamesOf(made, text, syntax, uses, expansion: null);
        var opaque = Unjudged(made, text, syntax, byStart, names, Remembered(name => IsOpaque(made, name)));
        WrongTypes(made, text, new SourceLists(text), syntax, byStart, resolver, opaque, names, findings, [], []);
        return findings;
    }
}
