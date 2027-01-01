using System.Collections.Frozen;

namespace Lispish;

// The settings of the language: (language :name value ...) in a file, and (:language ...) in a project.lsp. A setting is
// one entry in Settings, and what it means is read where it is used.
internal static class LanguageClause
{
    /// <summary>How types are judged where neither the file nor its project says.</summary>
    public static string DefaultTypes => Pretended.Value ?? "strict";

    private static readonly AsyncLocal<string?> Pretended = new();

    /// <summary>
    /// For tests of what is said in every file, whatever its mode: has <see cref="DefaultTypes"/> be another mode in what
    /// this thread goes on to do and start, until it is given null.
    /// </summary>
    internal static void Pretend(string? types) => Pretended.Value = types;

    /// <summary>The values that each setting takes.</summary>
    public static readonly FrozenDictionary<string, ValuesType> Settings = new Dictionary<string, ValuesType>
    {
        ["types"] = Choices.TypeModes
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private const string InFile = "(language :types :strict)";

    /// <summary>
    /// What is wrong with the names and values after the head of a clause; null if nothing is.
    /// </summary>
    /// <param name="inProject">Whether it is the clause of a project.lsp.</param>
    public static EvalException? Wrong(List clause, bool inProject = false)
    {
        var form = inProject ? "project: :language" : "language";
        var shape = inProject ? Project.RetiredStrictReplacement : InFile;
        var items = clause.ToArray()[1..];
        if (items.Length == 0)
            return Refuse(clause, $"{form} needs a setting, as in {shape}", "Missing setting",
                "no setting is given here", $"Write a name and a value, as in {shape}.");

        var seen = new Dictionary<string, SExprBase>(StringComparer.Ordinal);
        for (var i = 0; i < items.Length; i += 2)
        {
            if (items[i] is not KeywordValue word)
                return Refuse(items[i], $"{form}: {items[i].ToSyntax()} is not the name of a setting", "Not a setting",
                    "this is not the name of a setting", $"A setting is a name and a value, as in {shape}.");
            if (!Settings.TryGetValue(word.Name, out var values))
            {
                string[] near = [.. Suggest.Similar(word.Name, Settings.Keys).Select(n => ":" + n)];
                return Refuse(word, $"{form} has no setting :{word.Name}", "Unknown setting",
                    $"there is no :{word.Name} setting",
                    Suggest.DidYouMean(near)
                    ?? $"The settings are {Suggest.Join(Settings.Keys.Select(k => ":" + k).Order(StringComparer.Ordinal).ToArray())}.",
                    at => FixEdits.Renames(at, ":" + word.Name, near));
            }

            if (seen.TryGetValue(word.Name, out var first))
                return Refuse(word, $"{form}: :{word.Name} is written twice", "Setting written twice",
                    $"a second :{word.Name}", $"Keep one :{word.Name}.",
                    other: new Label(first.Position, $"the first :{word.Name}"));
            seen.Add(word.Name, word);
            if (i + 1 == items.Length)
                return Refuse(word, $"{form}: :{word.Name} has no value", "Setting without a value",
                    $":{word.Name} has no value", $"Write {values.Spelled()} after it.");
            if (!values.Written().Contains(items[i + 1].ToSyntax()))
                return WrongValue(form, word.Name, items[i + 1], values);
        }

        return null;
    }

    private static EvalException WrongValue(string form, string name, SExprBase value, ValuesType values)
    {
        var written = value.ToSyntax();
        var word = value switch
        {
            KeywordValue keyword => keyword.Name,
            Symbol symbol => symbol.Name,
            StringValue text => text.Value,
            _ => null
        };
        var allowed = values.Written();
        var near = word is null ? []
            : allowed.Contains(":" + word) ? [":" + word]
            : Suggest.Similar(word, [.. allowed.Select(v => v[1..])]).Select(v => ":" + v).ToArray();
        return Refuse(value, $"{form}: :{name} is {values.Spelled()}, not {written}", "Unknown value",
            $":{name} does not take this", Suggest.DidYouMean(near) ?? $"Write {values.Spelled()}.",
            at => value is KeywordValue
                ? FixEdits.Renames(at, written, near)
                : [.. near.Select(n => Fix.Replace(at, n)).OfType<Fix>()]);
    }

    private static EvalException Refuse(SExprBase at, string message, string title, string label, string hint,
        Func<SourcePosition, IReadOnlyList<Fix>>? fixes = null, Label? other = null) =>
        new(message, at.Position)
        {
            Explain = where => new Diagnostic(title)
            {
                Primary = new Label(where, label),
                Secondary = other is null ? [] : [other],
                Hint = hint,
                Fixes = fixes?.Invoke(where) ?? []
            }
        };

    private static bool IsClause(SExprBase code) =>
        code is List { IsEmpty: false, First: Symbol { Package: null } head } && Evaluator.Unprefixed(head.Name) == "language";

    /// <summary>
    /// Whether a file's own clause asks for strict types; null if it has none that says. Only the first form counts,
    /// or the one straight after (module ...).
    /// </summary>
    public static bool? StrictIn(IReadOnlyList<SExprBase> forms)
    {
        var at = forms is [List { IsEmpty: false } first, ..] && Evaluator.Is(first.First, "module") ? 1 : 0;
        return forms.Count > at && IsClause(forms[at]) ? Strict((List)forms[at]) : null;
    }

    /// <summary>What a clause says of strict types; null if it says nothing or is wrong.</summary>
    public static bool? Strict(List clause)
    {
        if (Wrong(clause) is not null) return null;
        var items = clause.ToArray();
        for (var i = 1; i + 1 < items.Length; i += 2)
            if (items[i] is KeywordValue { Name: "types" })
                return items[i + 1] is KeywordValue { Name: "strict" };
        return null;
    }

    /// <summary>What is wrong with where a clause is written; null if that is where one goes.</summary>
    /// <param name="offset">Where in the text the clause starts.</param>
    public static EvalException? Misplaced(List form, string text, int offset)
    {
        var top = Syntax.Of(text).Top;
        string Head(Node node) => node.Head is { } head ? Evaluator.Unprefixed(head.TextIn(text)) : "";
        var first = top.Count > 0 && Head(top[0]) == "module" ? 1 : 0;
        var index = top.FindIndex(n => n.Start == offset);
        if (index == first) return null;
        if (index < 0) return OutOfPlace(form);

        var before = top.Take(index).FirstOrDefault(n => Head(n) == "language");
        if (before is not null)
            return new EvalException("language: a file has one (language ...)", form.Position)
            {
                Explain = where => new Diagnostic("Language settings written twice")
                {
                    Primary = new Label(default, "a second (language ...)"),
                    Secondary = [new Label(In(where, before.Start), "the first one")],
                    Hint = "Write every setting in one (language ...)."
                }
            };

        var written = top[index].TextIn(text);
        return new EvalException("language: (language ...) goes before any other form", form.Position)
        {
            Explain = where => new Diagnostic("Language settings written late")
            {
                Primary = new Label(default, "this comes after another form"),
                Secondary = [new Label(In(where, top[first].Start), "the first form")],
                Hint = "Move it to the top of the file, after (module ...) if there is one.",
                Fixes =
                [
                    new Fix("Move it to the top",
                        [
                            new Edit(In(where, top[first].Start), 0, written + "\n"),
                            new Edit(In(where, offset), written.Length, "")
                        ],
                        Confidence.Likely)
                ]
            }
        };

        // A place in the same text as one that is known.
        SourcePosition In(SourcePosition same, int start)
        {
            var (line, character) = new LanguageServer.TextIndex(text).PositionOf(start);
            return same.Moved(line + 1, character + 1);
        }
    }

    public static EvalException OutOfPlace(List form) =>
        new("language: it goes at the top level of a file", form.Position)
        {
            Explain = _ => new Diagnostic("Language settings out of place")
            {
                Primary = new Label(default, "these are settings for a whole file"),
                Hint = "Write (language ...) by itself as the first form of its file, after (module ...) if there is one."
            }
        };
}
