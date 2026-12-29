namespace Lispish;

public sealed partial class Evaluator
{
    private static readonly string[] IsolationLevels = [":snapshot", ":serializable"];

    // Whether the parts of a dosync ask for snapshot isolation, or null if they ask for none, and the parts after the
    // option. A keyword on its own is a body that gives that keyword.
    internal static (bool? Snapshot, List Body) IsolationOption(string form, List parts, SourcePosition at)
    {
        if (parts.IsEmpty || parts.First is not KeywordValue option || parts.Count == 1 && option.Name != "isolation")
        {
            RefuseLaterIsolation(form, parts);
            return (null, parts);
        }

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

        if (body.Count > 1 && body.First is KeywordValue extra)
            throw extra.Name == "isolation"
                ? new EvalException($"{form}: :isolation is given twice", extra.Position)
                {
                    Explain = _ => new Diagnostic("Option given twice")
                    {
                        Primary = new Label(default, "the isolation is already given"),
                        Hint = $"Give it once, as in {example}."
                    }
                }
                : new EvalException($"{form}: unknown option {extra.ToSyntax()}", extra.Position)
                {
                    Explain = _ => UnknownOption(form, extra.ToSyntax(), [":isolation"], extra.Position)
                };

        RefuseLaterIsolation(form, body);
        return (chosen.Name == "snapshot", body);
    }

    private static void RefuseLaterIsolation(string form, List body)
    {
        foreach (var part in body)
        {
            if (part is not KeywordValue { Name: "isolation" } late || body.Count == 1) continue;
            throw new EvalException($"{form}: :isolation has to come before the body", late.Position)
            {
                Explain = _ => new Diagnostic("Option out of place")
                {
                    Primary = new Label(default, "this is after part of the body"),
                    Hint = $"Put it first, as in ({form} :isolation :snapshot (swap! total inc))."
                }
            };
        }
    }

    private void DefineIsolation() =>
        DefineBuiltin("%dosync-snapshot?", (args, at) =>
            Boolean(IsolationOption(((StringValue)args[0]).Value, (List)args[1], at).Snapshot == true));
}
