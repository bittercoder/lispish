namespace Lispish;

// What more there is to say when there is nothing that can be called.
public sealed partial class Evaluator
{
    private static EvalException NotAFunction(List call, SExprBase value) =>
        new($"Not a function: {call.First.ToSyntax()}", call.First.Position)
        {
            Explain = _ => new Diagnostic("Not a function")
            {
                Primary = new Label(default, $"this is {Blame.Describe(value)}"),
                Text = "Only a function can be called, and the first item of a list is what is called.",
                ActualIntro = "But this has the value:",
                Actual = Blame.Shown(value),
                Hint = NotAFunctionHint(call)
            }
        };

    // A literal at the front of a list is more likely to have been meant as data.
    private static string? NotAFunctionHint(List call) => call.First switch
    {
        KeywordValue keyword =>
            $"A keyword is not a function. To look an entry up, use (get collection {keyword.ToSyntax()}).",
        Symbol or List => null,
        _ => $"To write a list of values, use {Written("list", call.Select(i => i.ToSyntax()))} or '{call.ToSyntax()}."
    };

    internal static EvalException NoMethod(
        GenericFunction function, SExprBase[] args, string message, SourcePosition at) =>
        new(message, at)
        {
            Explain = _ =>
            {
                var given = $"({string.Join(' ', args.Select(Blame.TypeName))})";
                var methods = function.Specialisers
                    .Select(s => $"({string.Join(' ', s.Select(t => t?.Name ?? "any"))})").ToList();
                return new Diagnostic("No method")
                {
                    Primary = new Label(default, $"{function.Name} has no method for {given}"),
                    ExpectedIntro = "It has methods for:",
                    Expected = methods.Count == 0 ? null : string.Join('\n', methods),
                    Hint = function.ProtocolName is { } protocol ? $"Use extend to give the type the protocol {protocol}."
                        : methods.Count == 0 ? "It has no methods yet. Add one with defmethod."
                        : null
                };
            }
        };
}
