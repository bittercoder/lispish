namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>
    /// The options of namespaces, types and reflect: keywords that stand alone, such as <c>:recursive</c>, and
    /// <c>:match</c>, <c>:skip</c> and <c>:limit</c>, which are followed by a value.
    /// </summary>
    private sealed class QueryOptions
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

    private QueryOptions ReadOptions(List options, Environment env, string form, params string[] flags)
    {
        var read = new QueryOptions();
        while (!options.IsEmpty)
        {
            var option = options.First;
            options = options.Rest;
            var keyword = (option as KeywordValue)?.Name;
            if (keyword is not null && flags.Contains(keyword))
            {
                read.Flags.Add(keyword);
                continue;
            }

            if (keyword is not ("match" or "skip" or "limit"))
                throw new EvalException($"{form}: unknown option {option.ToSyntax()}", option.Position);
            if (options.IsEmpty) throw new EvalException($"{form}: :{keyword} needs a value", option.Position);

            var expression = options.First;
            options = options.Rest;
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
}
