namespace Lispish;

public sealed partial class Evaluator
{
    private static readonly string[] IsolationLevels = [":snapshot", ":serializable"];

    // Whether the parts of a dosync ask for snapshot isolation, and the parts after its option. A keyword on its own is
    // a body that gives that keyword.
    internal static (bool Snapshot, List Body) IsolationOption(string form, List parts, SourcePosition at)
    {
        if (parts.IsEmpty || parts.First is not KeywordValue option || parts.Count == 1 && option.Name != "isolation")
            return (false, parts);

        if (option.Name != "isolation")
            throw new EvalException($"{form}: unknown option {option.ToSyntax()}", option.Position)
            {
                Explain = _ => UnknownOption(form, option.ToSyntax(), [":isolation"], option.Position)
            };

        var example = $"({form} :isolation :snapshot (swap! total inc))";
        if (parts.Count == 1)
            throw new EvalException($"{form}: :isolation needs a level and then a body", option.Position)
            {
                Explain = _ => new Diagnostic("Missing isolation level")
                {
                    Primary = new Label(default, "nothing follows this"),
                    Hint = $"Give :snapshot or :serializable and then the body, as in {example}."
                }
            };

        var level = parts.Rest.First;
        if (level is not KeywordValue { Name: "snapshot" or "serializable" } chosen)
            throw new EvalException(
                $"{form}: :isolation expects :snapshot or :serializable, got {level.ToSyntax()}", at)
            {
                Explain = _ =>
                {
                    var similar = Suggest.Similar(level.ToSyntax(), IsolationLevels);
                    return new Diagnostic("Unknown isolation level")
                    {
                        Primary = new Label(level.Position, "this is not an isolation level"),
                        Hint = Suggest.DidYouMean(similar) ?? $"Use :snapshot or :serializable, as in {example}.",
                        Fixes = level.Position.IsKnown ? FixEdits.Renames(level.Position, level.ToSyntax(), similar) : []
                    };
                }
            };

        var body = parts.Rest.Rest;
        if (body.IsEmpty)
            throw new EvalException($"{form}: needs a body after its options", at)
            {
                Explain = _ => new Diagnostic("Missing body")
                {
                    Primary = new Label(default, "this has nothing to run"),
                    Hint = $"Write what it should run, as in {example}."
                }
            };

        return (chosen.Name == "snapshot", body);
    }

    private void DefineIsolation() =>
        DefineBuiltin("%dosync-snapshot?", (args, at) =>
            Boolean(IsolationOption(((StringValue)args[0]).Value, (List)args[1], at).Snapshot));
}
