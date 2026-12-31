namespace Lispish;

// (declare rule...) at the start of a function's body, after its doc.
internal static class DeclaredRules
{
    // How each rule is written and what it does, by its word.
    public static readonly IReadOnlyDictionary<string, (RuleKind Kind, string Signature, string Doc)> Words =
        new Dictionary<string, (RuleKind, string, string)>(StringComparer.Ordinal)
        {
            ["only"] = (RuleKind.Only, "(only name... :when parameter value)",
                "The names may be given only when the parameter has the value, or one of a vector of values."),
            ["require"] = (RuleKind.Require, "(require name... :when parameter value)",
                "The names have to be given when the parameter has the value."),
            ["limit"] = (RuleKind.Limit, "(limit name [value...] :when parameter value)",
                "The name takes only these values when the parameter has the value."),
            ["exactly-one"] = (RuleKind.ExactlyOne, "(exactly-one name...)", "One of the names is given, and no more."),
            ["at-most-one"] = (RuleKind.AtMostOne, "(at-most-one name...)", "No more than one of the names is given."),
            ["together"] = (RuleKind.Together, "(together name...)", "All of the names are given, or none of them."),
            ["where-type"] = (RuleKind.WhereType, "(where-type variable type)",
                "A type variable of the function takes only values of the .NET type, such as System.IComparable<A>.")
        };

    // "pure" says of the whole function that it only works out a result.
    public const string Pure = "pure";

    public const string PureDoc = "The function only works out a result from its arguments, which is checked.";

    public static bool IsPure(SExprBase written) => written is Symbol { Package: null, Name: Pure };

    public static string WordOf(RuleKind kind) => Words.First(w => w.Value.Kind == kind).Key;

    // Macros declare their shape the same way, which is not this.
    public static bool IsDeclaration(SExprBase code) =>
        code is List { IsEmpty: false, First: Symbol { Package: null, Name: "declare" } } list
        && !MacroShape.IsShapeDeclaration(list);

    // The same, of code that is being edited, whose rules may not be written yet.
    public static bool IsDeclaration(string text, Node node) =>
        node.Children is [var head, ..] && text.AsSpan(head.Start, head.End - head.Start) is "declare"
        && !MacroShape.IsShapeDeclaration(text, node);

    /// <summary>
    /// The rules of a declaration. The parameters are those of the function, each with whether it may be left out.
    /// </summary>
    /// <param name="choices">The only values that a parameter takes, or null where it takes others.</param>
    public static IReadOnlyList<ArgumentRule> Read(List declaration, IReadOnlyList<(string Name, bool MayBeLeftOut, bool IsRest)> parameters,
        IReadOnlyList<string>? variables = null, Func<string, (IReadOnlyList<TypeValue> Values, bool IsEnum)?>? choices = null,
        string function = "the function")
    {
        if (declaration.Count < 2)
            throw Wrong(declaration, "Missing part", "declare needs a rule", "nothing is declared",
                "Write a rule, as in (declare (exactly-one path url)).");
        IReadOnlyList<ArgumentRule> rules = [.. declaration.Rest.Where(rule => !IsPure(rule)).Select(rule => ReadRule(rule, declaration, parameters, variables))];
        if (choices is null) return rules;
        return [.. rules.Select(rule => MarkEnums(rule, Among))];

        // A value that the parameter never has would leave the rule saying nothing, without saying so.
        // Gives whether the parameter takes an enum.
        bool Among(string parameter, IReadOnlyList<SExprBase> values)
        {
            if (choices(parameter) is not var (takes, isEnum)) return false;
            // As a call is compared with a rule: only a member of an enum is found however it is written.
            bool Is(KeywordValue written, KeywordValue taken) => isEnum
                ? DotNet.SameMember(taken.Name, written.Name)
                : taken.Equals(written);
            foreach (var value in values)
                if (value is KeywordValue keyword && !takes.Any(t => t.Value is KeywordValue taken && Is(keyword, taken)))
                    throw Evaluator.WrongChoice(function, parameter, takes, value,
                        value.Position.IsKnown ? value.Position : declaration.Position, atArgument: value.Position.IsKnown);
            return isEnum;
        }
    }

    // Marks which of a rule's parameters take an enum, whose values are found however they are spelled.
    public static ArgumentRule MarkEnums(ArgumentRule rule, Func<string, IReadOnlyList<SExprBase>, bool> isEnum) => rule with
    {
        MatchesEnum = rule.When is { } deciding && isEnum(deciding, rule.Matches),
        AllowsEnum = rule.Kind == RuleKind.Limit && isEnum(rule.Names[0], rule.Allowed)
    };

    private static ArgumentRule ReadRule(SExprBase written, List declaration,
        IReadOnlyList<(string Name, bool MayBeLeftOut, bool IsRest)> parameters, IReadOnlyList<string>? variables)
    {
        var at = written.Position.IsKnown ? written.Position : declaration.Position;
        if (written is not List { IsEmpty: false, First: Symbol word } list || !Words.TryGetValue(word.Name, out var rule))
        {
            var head = written is List { IsEmpty: false, First: Symbol found } ? found : null;
            var near = head is null ? [] : Suggest.Similar(head.Name, Words.Keys).ToList();
            throw Wrong((SExprBase?)head ?? written, "Unknown rule", $"{(head?.Name ?? written.ToSyntax())} is not a rule",
                "no rule has this name",
                Suggest.DidYouMean(near) ?? $"The rules are {Suggest.Join(Words.Keys.ToList())}.",
                head is { Position.IsKnown: true } ? FixEdits.Renames(head.Position, head.Name, near) : [], at);
        }

        EvalException Shape(SExprBase? wrong = null) => Wrong(wrong ?? list, "Wrong rule",
            $"{word.Name} is written {rule.Signature}", "this does not have that shape",
            $"Write it as {rule.Signature}.", fallback: at);

        var items = list.Rest.ToList();
        if (rule.Kind == RuleKind.WhereType)
        {
            if (items is not [Symbol variable, Symbol constraint]) throw Shape();
            if (variables is not null && !variables.Contains(variable.Name))
                throw Wrong(variable, "Unknown type variable", $"the function has no type variable {variable.Name}",
                    "no variable has this name",
                    $"Declare it after the function's name, as in (defn name<{variable.Name}> ...).", fallback: at);
            if (!TypeRules.TryFindConstraint(constraint.Name, out _))
                throw Wrong(constraint, "Unknown type", $"{constraint.Name} is not a .NET type", "no .NET type has this name",
                    "Write the full name, as in System.IComparable<A>.", fallback: at);
            return new ArgumentRule(rule.Kind, [variable.Name]) { Allowed = [constraint], At = at };
        }

        var when = items.FindIndex(i => i is KeywordValue { Name: "when" });
        var conditional = rule.Kind is RuleKind.Only or RuleKind.Require or RuleKind.Limit;
        if (conditional != when >= 0 || conditional && items.Count != when + 3) throw Shape();

        var named = conditional ? items.GetRange(0, when) : items;
        IReadOnlyList<SExprBase> allowed = [];
        if (rule.Kind == RuleKind.Limit)
        {
            if (named.Count != 2 || Values(named[1]) is not { Count: > 0 } values) throw Shape();
            (allowed, named) = (values, [named[0]]);
        }

        var least = conditional ? 1 : 2;
        if (named.Count < least) throw Shape();

        string Name(SExprBase item, bool mayBeRequired, bool oneValue)
        {
            if (item is not Symbol symbol) throw Shape(item);
            var found = parameters.FirstOrDefault(p => p.Name == symbol.Name);
            if (found.Name is null)
            {
                var near = Suggest.Similar(symbol.Name, parameters.Select(p => p.Name)).ToList();
                throw Wrong(symbol, "Unknown parameter", $"the function has no parameter {symbol.Name}",
                    "no parameter has this name",
                    Suggest.DidYouMean(near) ?? "Name one of the function's own parameters.",
                    symbol.Position.IsKnown ? FixEdits.Renames(symbol.Position, symbol.Name, near) : [], at);
            }

            if (!mayBeRequired && !found.MayBeLeftOut)
                throw Wrong(symbol, "Parameter always given",
                    $"{symbol.Name} is always given, so {word.Name} says nothing of it", "this cannot be left out",
                    $"Declare {symbol.Name} after &optional or &key, or take it out of the rule.", fallback: at);
            if (oneValue && found.IsRest)
                throw Wrong(symbol, "Many arguments",
                    $"{symbol.Name} takes several arguments, so it has no one value", "this is the rest parameter",
                    "Check the values of a rest parameter with a type on it.", fallback: at);
            return symbol.Name;
        }

        var names = named.Select(n => Name(n, rule.Kind == RuleKind.Limit, oneValue: rule.Kind == RuleKind.Limit)).ToList();
        if (!conditional) return new ArgumentRule(rule.Kind, names) { At = at };

        var deciding = Name(items[when + 1], mayBeRequired: true, oneValue: true);
        if (Values(items[when + 2]) is not { Count: > 0 } matches) matches = [items[when + 2]];
        if (allowed.Concat(matches).FirstOrDefault(v => !TypeSyntax.IsLiteral(v)) is { } unwritten)
            throw Wrong(unwritten, "Not a value", $"{unwritten.ToSyntax()} is not a value written out",
                "a rule cannot compare with this", "Write a value such as :file, \"file\", 1 or true.", fallback: at);
        return new ArgumentRule(rule.Kind, names) { Allowed = allowed, When = deciding, Matches = matches, At = at };

        static IReadOnlyList<SExprBase>? Values(SExprBase written) => written is VectorValue ? [.. BindingList.Items(written)!] : null;
    }

    private static EvalException Wrong(SExprBase at, string title, string message, string label, string hint,
        IReadOnlyList<Fix>? fixes = null, SourcePosition fallback = default) =>
        new($"declare: {message}", at.Position.IsKnown ? at.Position : fallback)
        {
            Explain = _ => new Diagnostic(title)
            {
                Primary = new Label(default, label),
                Hint = hint,
                Fixes = fixes ?? []
            }
        };
}
