namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>
    /// The options of namespaces, types and reflect: keywords that stand alone, such as <c>:recursive</c>, and
    /// <c>:match</c>, <c>:skip</c> and <c>:limit</c>, which are followed by a value.
    /// </summary>
    internal sealed class QueryOptions
    {
        public HashSet<string> Flags { get; } = new(StringComparer.Ordinal);
        public string? Match { get; set; }
        public int Skip { get; set; }
        public int Limit { get; set; } = int.MaxValue;

        /// <summary>The results whose name contains the text to match, then the slice of them asked for.</summary>
        public SExprBase[] Apply<T>(IEnumerable<T> results, Func<T, string> name) where T : SExprBase =>
        [
            .. results
                .Where(r => Match is null || name(r).Contains(Match, StringComparison.OrdinalIgnoreCase))
                .Skip(Skip)
                .Take(Limit)
        ];
    }

    internal QueryOptions ReadOptions(List options, Environment env, string form, params string[] flags)
    {
        var read = new QueryOptions();
        while (!options.IsEmpty)
        {
            var (keyword, expression) = NextOption(ref options, form, flags);
            if (expression is null)
            {
                read.Flags.Add(keyword);
                continue;
            }

            var value = Eval(expression, env);
            if (keyword == "match")
            {
                read.Match = value is StringValue text
                    ? text.Value
                    : throw new EvalException($"{form}: :match expects a string", expression.Position);
                continue;
            }

            if (value is not IntValue { Value: >= 0 and var n })
                throw new EvalException($"{form}: :{keyword} expects a count of zero or more", expression.Position);
            var count = (int)Math.Min(n, int.MaxValue);
            if (keyword == "skip") read.Skip = count;
            else read.Limit = count;
        }

        return read;
    }

    // The next option, and the code that follows it where it is not a flag. A name that is not an option is refused
    // here, before anything is evaluated.
    private static (string Keyword, SExprBase? Value) NextOption(ref List options, string form, string[] flags)
    {
        var option = options.First;
        options = options.Rest;
        var keyword = (option as KeywordValue)?.Name;
        if (keyword is not null && flags.Contains(keyword)) return (keyword, null);

        if (keyword is not ("match" or "skip" or "limit"))
            throw new EvalException($"{form}: unknown option {option.ToSyntax()}", option.Position);
        if (options.IsEmpty) throw new EvalException($"{form}: :{keyword} needs a value", option.Position);

        var value = options.First;
        options = options.Rest;
        return (keyword, value);
    }

    // For an async function, which evaluates the values before the form is run.
    internal static void CheckOptionNames(List options, string form, params string[] flags)
    {
        while (!options.IsEmpty) NextOption(ref options, form, flags);
    }
}
