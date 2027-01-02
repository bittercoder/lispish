using Lispish.LanguageServer;
namespace Lispish;

/// <summary>How the call being written at the cursor is written: its signature, and which part the cursor is at.</summary>
/// <param name="Label">The signature, such as "(map f coll &amp; colls)".</param>
/// <param name="Parameters">Where each parameter is in the label, as a start and an end.</param>
/// <param name="Active">The parameter that the next argument is, or the last if that one takes the rest; -1 on the name.</param>
/// <param name="Hint">What can be written next, where the signature leaves that to the words option and member; else null.</param>
public sealed record SignatureLine(string Label, IReadOnlyList<(int Start, int End)> Parameters, int Active, string? Hint = null)
{
    /// <summary>The name of the function or form that is called, for asking more of it; null for a .NET method.</summary>
    public string? Name { get; init; }

    // The options that the rules of the function no longer allow.
    internal IReadOnlySet<string>? Excluded { get; init; }

    /// <summary>Where the call starts in the text.</summary>
    public int Start { get; init; }

    /// <summary>What is said of the types of the call beyond what the label shows, such as what it returns; null if nothing.</summary>
    public string? Result { get; init; }

    // The way of calling that the line is written from; null for a .NET method.
    internal CallSignature? Way { get; init; }

    /// <summary>Calls that show how the name is used; null if none is written, or the text defines the name.</summary>
    public string? Example { get; init; }
}

/// <summary>Finds the signature of the call that the cursor is inside, in source that may well be unfinished.</summary>
public sealed partial class SignatureHelper(Evaluator evaluator)
{
    private readonly FormRegistry? _forms;

    // The types found while answering one question, as each way of calling asks after the same arguments.
    private readonly Dictionary<(string, int, string), TypeExpr?> _asked = [];

    /// <summary>The forms there are, and the shapes of the macros that the text may call.</summary>
    internal FormRegistry Forms
    {
        get => _forms ?? evaluator.EditingForms;
        init => _forms = value;
    }

    /// <summary>The type names that the files which the text requires give to types.</summary>
    internal IReadOnlyDictionary<string, string> Imported { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The signature of a function that another file defines, by the name at an offset of the text, where a host can see
    /// other files.
    /// </summary>
    internal Func<string, int, CallSignature?>? Elsewhere { get; init; }

    /// <summary>The constraints that other files bring, where a host can see them.</summary>
    internal Func<IEnumerable<(string Name, Constraint Constraint)>>? RequiredConstraints { get; init; }

    internal Func<IEnumerable<UserConversion>>? RequiredConversions { get; init; }

    // The constraint whose value is being written in a type, as the pattern of (String :matches |).
    private SignatureLine? ConstraintLine(string text, Node list, int cursor)
    {
        var start = SourceReaders.Of(text).NameStart(cursor);
        var before = list.Children.Skip(1).Where(c => c.Start < start && c.End <= start).ToList();
        var at = before.FindLastIndex(c => text[c.Start] == ':');
        if (at < 0
            || text[(before[at].Start + 1)..before[at].End] is var name && Completer.ConstraintsSeen(text).GetValueOrDefault(name) is not { } found)
            return null;
        var active = before.Count - at - 1;
        if (active >= found.Parameters.Count) return null;
        return Line(":" + name, [.. found.Written], active) with { Name = ":" + name, Start = list.Start };
    }

    private static IReadOnlySet<string>? ExcludedAt(CallSignature way, string text, Node list, int cursor)
    {
        if (way.Rules.Count == 0) return null;
        var written = WrittenBefore(way, text, list, cursor);
        return RuleCheck.Excluded(way.Rules, written.ContainsKey, n => RuleCheck.ValueOf(way, written, n, complete: false));
    }

    // What a call has for each parameter before the cursor's word.
    internal static Dictionary<string, (SExprBase? Keyword, SExprBase? Value)> WrittenBefore(
        CallSignature way, string text, Node list, int cursor)
    {
        var start = SourceReaders.Of(text).NameStart(cursor);
        var items = list.Children.Skip(1).Where(c => c.Start < start && c.End <= start)
            .Select(c => RuleCheck.Read(text[c.Start..c.End]) ?? new Symbol("?")).ToList();
        return RuleCheck.Written(way, items, i => (i as KeywordValue)?.Name, out _);
    }

    private Completer Completer => new(evaluator)
    {
        Imported = Imported, Forms = Forms, RequiredConstraints = RequiredConstraints, RequiredConversions = RequiredConversions, Asked = _asked
    };

    /// <summary>The signature of the innermost call around the cursor, or null outside a call.</summary>
    public SignatureLine? At(string text, int cursor) =>
        CallsAround(text, cursor).FirstOrDefault() is not { Lines: not null } found ? null
        : found.Lines[found.Chosen] is var call && call.Name is { } name && DefinedIn(text, Syntax.Of(text), name) is null
            ? call with { Example = evaluator.ExampleOf(name) }
            : found.Lines[found.Chosen];

    /// <summary>The signatures of all the calls around the cursor, innermost first.</summary>
    public IReadOnlyList<SignatureLine> Enclosing(string text, int cursor) =>
        [.. CallsAround(text, cursor).Select(c => c.Lines[c.Chosen])];

    // The type of the parameter that the argument at the cursor is for, in the innermost call around it.
    internal TypeExpr? ParameterTypeAt(string text, int cursor) =>
        CallAt(text, cursor) is var (way, list) ? ValueHelp.ParameterAt(way, text, list, cursor)?.Type : null;

    // Whether what is given for the argument being written is converted.
    internal bool Converts(string text, int cursor) =>
        CallAt(text, cursor) is var (way, list) && ValueHelp.ParameterAt(way, text, list, cursor) is { } found
        && found.Admission is { Converted: true, Written: null, Rejects.Count: 0 };

    // Who is asked what a function of the text gives, where the editor has no check of its own to ask.
    internal Func<string, string, string?>? Worked { get; init; }

    private CallSignature? Own(string text, Syntax syntax, string name) =>
        DefinedIn(text, syntax, name)?.WorkedBy(() =>
            (Worked ?? WorkedAlone(evaluator))(text, name));

    internal static Func<string, string, string?> WorkedAlone(Evaluator evaluator) => (text, name) =>
        new Checker(() => evaluator, session: evaluator.SessionScope).ResultWorked(text, name);

    private (CallSignature Way, Node List)? CallAt(string text, int cursor)
    {
        if (CallsAround(text, cursor).FirstOrDefault() is not { Lines: not null } found) return null;
        var line = found.Lines[found.Chosen];
        var list = Syntax.Of(text).Around(cursor);
        while (list is not null && list.Kind != NodeKind.List) list = list.Parent;
        return list is not null && list.Start == line.Start && line.Way is { } way && line.Active >= 0 ? (way, list) : null;
    }

    // The argument being written, if the innermost list is a call and the argument takes one of a set of values.
    internal ValueHelp.Argument? ArgumentAt(string text, int cursor) =>
        CallAt(text, cursor) is var (way, list) ? ValueHelp.At(evaluator, way, text, list, cursor) : null;

    /// <summary>
    /// The innermost call around the cursor, past its name, with a line for each way of writing it, such as each overload of a
    /// .NET method, and which of them fits; null outside a call.
    /// </summary>
    internal (IReadOnlyList<SignatureLine> Lines, int Chosen)? WaysAt(string text, int cursor) =>
        CallsAround(text, cursor).Where(c => c.Lines[c.Chosen].Active >= 0)
            .Select(c => ((IReadOnlyList<SignatureLine>, int)?)c).FirstOrDefault();

    private IEnumerable<(IReadOnlyList<SignatureLine> Lines, int Chosen)> CallsAround(string text, int cursor)
    {
        // What a session has may have changed since the last question.
        _asked.Clear();
        cursor = Math.Clamp(cursor, 0, text.Length);
        // In the braces of a template, what is written is code. InTemplate keeps offsets, and the calls around the
        // template are found there too.
        var found = new HashSet<int>();
        if (Completer.InTemplate(text, cursor) is { Length: > 0 } code)
            foreach (var inner in CallsAround(code, cursor))
            {
                found.Add(inner.Lines[inner.Chosen].Start);
                yield return inner;
            }

        var syntax = Syntax.Of(text);
        var typing = SourceReaders.Of(text).NameStart(cursor);
        var forms = Forms;
        var locals = CompletionScope.Locals(text, syntax, cursor, typing, forms).Select(l => l.Name).ToHashSet();

        var seen = FormsInText.Of(text, forms, syntax);
        var completer = Completer;

        // A call is a list around the cursor whose head is something known.
        for (var list = syntax.Around(cursor); list is not null; list = list.Parent)
        {
            if (ParameterLine(text, list, cursor) is { } parameter)
            {
                yield return ([parameter], 0);
                continue;
            }

            // The code in a template may have given this line already.
            if (GuidedLine(text, syntax, list, cursor, locals) is { } guided && found.Add(guided.Start))
            {
                yield return ([guided], 0);
                continue;
            }

            if (list.Kind != NodeKind.List || found.Contains(list.Start)) continue;
            if (list.Children.Count == 0 || list.Children[0].Kind != NodeKind.Atom) continue;
            var head = list.Children[0];
            var onName = cursor <= head.End;
            var name = text[head.Start..head.End];
            // In a type, the words are type operators, whatever else has their names.
            if (TypePlace.IsInType(text, list))
            {
                if (!onName && ConstraintLine(text, list, cursor) is { } constraint)
                {
                    yield return ([constraint], 0);
                }
                else if (TypeHelp.Operators.TryGetValue(name, out var type))
                {
                    var way = CallSignature.ReadAll(type.Signature)[0];
                    var parameters = way.Words.ToList();
                    var at = onName ? -1 : Math.Min(PlaceAt(parameters, text, list, cursor), parameters.Count - 1);
                    yield return ([Line(way.Name, parameters, at) with { Name = name, Start = list.Start }], 0);
                }

                continue;
            }

            if (list.Parent is { } around && DeclaredRules.IsDeclaration(text, around)
                && DeclaredRules.Words.TryGetValue(name, out var rule))
            {
                var parameters = FormHelp.Parse(rule.Signature).Parameters.ToList();
                var at = onName ? -1 : Math.Min(PlaceAt(parameters, text, list, cursor), parameters.Count - 1);
                yield return ([Line(name, parameters, at) with { Name = name, Start = list.Start }], 0);
                continue;
            }

            // A method that is being declared or written is named by its type, whatever else has the name.
            if (MemberLine(text, list, cursor) is { } member)
            {
                yield return ([member], 0);
                continue;
            }

            if (locals.Contains(name))
            {
                if (LocalFunctionLine(text, list, name, cursor) is { } local) yield return ([local], 0);
                continue;
            }

            // A function of the program's own, in this file or another.
            var own = Own(text, syntax, name) ?? Elsewhere?.Invoke(name, head.Start);
            var ways = seen.Find(name) is { FromMacro: true } macro
                ? CallSignature.ReadAll(MacroShape.Named(macro, name).Signature)
                : WaysOf(text, list, name, own);
            if (ways.Count == 0)
            {
                if (!onName && completer.MethodsNamed(name, text, cursor, list) is { } method)
                {
                    var (lines, chosen) = DotNetLines(method, list, cursor);
                    yield return ([.. lines.Select(l => l with { Start = list.Start })], chosen);
                }
                continue;
            }
            // Of two ways of writing a form, the one that fits has a list first if the first argument is one.
            var firstIsList = list.Children.Count > 1 && list.Children[1].Kind == NodeKind.List;
            var chosenWay = Math.Max(0, ways.ToList().FindIndex(w => w.Words is [var first, ..] && first.StartsWith('(') == firstIsList));
            // A function of the program's own that has the name passes nothing on that is known of.
            var forwarded = own is not null ? null
                : Forwarding.Of(name, text, list, cursor, function => text[function.Start..function.End] is var target && !locals.Contains(target)
                    ? Own(text, syntax, target) ?? Elsewhere?.Invoke(target, function.Start) ?? RequiredOrSession(text, target)
                    : null);
            if (forwarded is { } passed) (ways, chosenWay) = ([passed.Signature], 0);
            ways = [.. ways.Select(way => Filled(way, text, list, cursor))];
            var excluded = ExcludedAt(ways[chosenWay], text, list, cursor);
            var shownWays = ways.Select(w => (w.Name, Parameters: FormHelp.ShownOptions([.. w.Words]))).ToList();
            if (excluded is not null)
                shownWays[chosenWay].Parameters.RemoveAll(p => p.StartsWith("[:", StringComparison.Ordinal) && excluded.Contains(NameOf(p)));
            var fitting = shownWays[chosenWay].Parameters;
            var active = onName ? -1 : (forwarded is null ? ActivePart(seen.Find(name)?.Described, text, list, cursor) : null)
                ?? PlaceAt(fitting, text, list, cursor);
            // [option...] stands for any number of items, so it stays the one in use.
            if (FormHelp.Repeats(fitting) || fitting is [.., "[option...]"]) active = Math.Min(active, fitting.Count - 1);
            var argument = onName ? null : ValueHelp.At(evaluator, ways[chosenWay], text, list, cursor);
            if (argument is not null && fitting.FindIndex(p => NameOf(p) == argument.Parameter) is var named and >= 0)
                active = named;

            // In the body of a class, an interface or an object, what can be written is spelled out, once the name is past.
            var values = argument is null ? null : HintOf(argument);
            var hint = FormHelp.Bodies.TryGetValue(Evaluator.Unprefixed(name), out var body) && active >= (Evaluator.Unprefixed(name) == "reify" ? 0 : 1) ? FormHelp.Hint(body) : null;
            if (active >= 1) hint ??= completer.StillToImplement(text, list);
            hint ??= values;
            // What the program has by the name is not what the guides are of.
            if (own is null && !IsOwnInSession(name) && forwarded is null && active >= 0 && active < fitting.Count)
                hint ??= Guides.Of(name).FirstOrDefault(g => g.Word == fitting[active])?.Hint;
            var called = forwarded?.Target ?? name;
            yield return ([.. shownWays.Select((w, i) => Line(w.Name, w.Parameters, active) with
            {
                Hint = i == chosenWay ? hint : null,
                Way = ways[i],
                Result = ForCall(ways[i], text, list).TypeNote(),
                Name = called,
                Excluded = excluded,
                Start = list.Start
            })], chosenWay);
        }
    }

    // The way of calling with the result that what is written picks, where a match-arg says it.
    private static CallSignature ForCall(CallSignature way, string text, Node list) =>
        way.Result is { Spelling.Match: { } match } all
        && RuleCheck.ValueOf(way, WrittenBefore(way, text, list, list.End), match.Parameter, complete: false) is { } given
            ? way.Returning(match.For(all, given))
            : way;

    // The name of the parameter that a word of a signature line writes: "x", "(x 1)", "[:x 1]", "[x]" or "& x".
    private static string NameOf(string shown) =>
        shown.TrimStart('&', ' ', '[', '(', ':').Split(' ', ']', ')')[0];

    private static string HintOf(ValueHelp.Argument argument)
    {
        const int most = 12;
        var values = argument.Values.Where(v => v.Value is not NilValue).Select(v => v.Value.ToSyntax()).ToList();
        var listed = string.Join("  ", values.Take(most));
        return $"{argument.Label}: {listed}" + (values.Count > most ? $"  and {values.Count - most} more" : "");
    }

    private static SignatureLine Line(string written, IReadOnlyList<string> parameters, int active, string prefix = "")
    {
        var label = $"({prefix}{string.Join(' ', parameters.Prepend(written))})";
        var from = prefix.Length + written.Length + 2;
        var ranges = new List<(int, int)>();
        foreach (var parameter in parameters)
        {
            ranges.Add((from, from + parameter.Length));
            from += parameter.Length + 1;
        }

        return new SignatureLine(label, ranges, active);
    }

    /// <summary>
    /// The parameter that is at the cursor in a form whose signature has one for each of its parts: the part that the
    /// item there is for, or that the next one would be. Null where counting what is written is all there is.
    /// </summary>
    internal static int? ActivePart(FormShape? shape, string text, Node call, int cursor)
    {
        if (shape is not { OneParameterPerPart: true, Parts: { Count: > 0 } parts }) return null;
        var matcher = PartMatcher.ForForm(parts);
        var at = 0;
        foreach (var item in call.Children.Skip(1))
        {
            var part = matcher.NextOf(text, item);
            at = IndexOf(parts, matcher.Option ?? part);
            if (item.End >= cursor) return at;
        }

        return IndexOf(parts, matcher.Next(null, null));

        // What is beyond the parts leaves the last one in use.
        static int IndexOf(IReadOnlyList<FormPart> parts, FormPart part)
        {
            for (var i = 0; i < parts.Count; i++)
                if (ReferenceEquals(parts[i], part))
                    return i;
            return parts.Count - 1;
        }
    }

    /// <summary>
    /// The parameter at the cursor, taking the items written one by one and passing over an optional parameter that an
    /// item cannot be, such as [doc] where no string is written.
    /// </summary>
    internal static int PlaceAt(List<string> parameters, string text, Node call, int cursor) =>
        PlaceAt(parameters, text, call.Children.Skip(1).ToList(), cursor);

    private static int PlaceAt(List<string> parameters, string text, List<Node> items, int cursor)
    {
        var at = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var option = OptionFor(item);
            if (option >= 0)
            {
                // An option such as [:culture culture] takes the item after its keyword too.
                if (item.End >= cursor || parameters[option].Contains(' ') && (++i == items.Count || items[i].End >= cursor))
                    return option;
                at = option + 1;
                continue;
            }

            // A keyword that no word names, such as :record, is one of the options, whatever has not been written before it.
            if (item.Kind == NodeKind.Atom && text[item.Start] == ':' && parameters is [.., "[option...]"]
                && at < parameters.Count - 1 && !IsOption(parameters[at]))
                at = parameters.Count - 1;

            // defn also takes its doc string after the parameters, where the signature has no place for it.
            if (IsDocAfterParameters(i))
            {
                if (item.End >= cursor) return parameters.IndexOf("[doc]");
                continue;
            }

            while (at < parameters.Count - 1 && !CanBe(i, parameters[at])) at++;
            // An item is one more of what repeats unless it starts as the optional list after it does.
            if (FollowsARepeat(at) && !StartsAs(item, parameters[at])) at--;
            if (item.End >= cursor) return at;
            at++;
        }

        if (items.Count > 0 && FollowsARepeat(at)) at--;

        // What is written next is more often the body than the result's type that may come before it.
        if (at < parameters.Count - 1 && parameters[at].StartsWith("[:returns ", StringComparison.Ordinal)) at++;

        // Once the last option is written, one that is not is what could come next.
        if (at < parameters.Count || parameters.Count == 0 || !IsOption(parameters[^1])) return at;
        var given = items.Select(item => text[item.Start..item.End]).ToHashSet();
        var unused = parameters.FindIndex(p => IsOption(p) && !given.Contains(p[1..p.IndexOfAny([' ', ']'])]));
        return unused >= 0 ? unused : parameters.Count - 1;

        static bool IsOption(string parameter) => parameter.StartsWith("[:", StringComparison.Ordinal);

        bool IsDocAfterParameters(int i) =>
            items[i].Kind == NodeKind.String && i + 1 < items.Count && i > 0 && items[i - 1].IsSequence
            && (i < 2 || items[i - 2].Kind != NodeKind.String)
            && at > 0 && parameters[at - 1] == "[parameter...]" && parameters.IndexOf("[doc]") >= 0;

        int OptionFor(Node item)
        {
            if (item.Kind != NodeKind.Atom || text[item.Start] != ':') return -1;
            var keyword = text[item.Start..item.End];
            for (var i = 0; i < parameters.Count; i++)
                if (parameters[i] == $"[{keyword}]" || parameters[i].StartsWith($"[{keyword} ", StringComparison.Ordinal))
                    return i;
            // One that is still being typed is the option that it starts.
            return item.End >= cursor
                ? parameters.FindIndex(p => p.StartsWith($"[{keyword}", StringComparison.Ordinal))
                : -1;
        }

        // Whether a place is an list, such as [(after milliseconds body...)] or (finally body...), after a word that repeats.
        bool FollowsARepeat(int place) =>
            place > 0 && place < parameters.Count && parameters[place].TrimStart('[').StartsWith('(')
            && parameters[place - 1].EndsWith("...", StringComparison.Ordinal);

        bool StartsAs(Node item, string parameter) =>
            item.Head is { } head && parameter.TrimStart('[').StartsWith($"({head.TextIn(text)} ", StringComparison.Ordinal);

        bool CanBe(int i, string parameter) => parameter switch
        {
            "\"doc\"" or "\"doc\"?" => items[i].Kind == NodeKind.String,
            ":struct?" => text[items[i].Start..items[i].End] == ":struct",
            // After the parameters, a string that nothing follows is the body and not its doc.
            "[doc]" => items[i].Kind == NodeKind.String && (i + 1 < items.Count || i == 0 || !items[i - 1].IsSequence),
            _ when parameter.StartsWith("[:", StringComparison.Ordinal) => false,
            _ when parameter.StartsWith("[(:", StringComparison.Ordinal) => items[i].Head?.Start is { } head && text[head] == ':',
            _ => true
        };
    }

    /// <summary>
    /// A call of a .NET method as a line for each overload, and which of them fits what has been written: the first with room
    /// for the argument being written, or else the one with most parameters. A method written .Member is shown with its dot.
    /// </summary>
    internal static (IReadOnlyList<SignatureLine> Lines, int Chosen) DotNetLines(
        (string Name, List<List<string>> Overloads, int Skip) method, Node call, int cursor)
    {
        var written = Math.Max(0, call.Children.Skip(1).Count(c => c.End < cursor) - method.Skip);
        var chosen = method.Overloads.FindIndex(o => o.Count > written || o.Count > 0 && o[^1].StartsWith("& "));
        // Those that can fit come first, so the first of the longest is one of them where any is.
        var most = method.Overloads.Max(o => o.Count);
        if (chosen < 0) chosen = method.Overloads.FindIndex(o => o.Count == most);

        var name = (method.Skip == 1 ? "." : "") + method.Name;
        var hint = method.Overloads.Count > 1 ? $"{method.Overloads.Count} overloads" : null;
        var lines = method.Overloads.Select(parameters =>
            Line(name, parameters, Math.Min(written, Math.Max(parameters.Count - 1, 0))) with { Hint = hint }).ToList();
        return (lines, chosen);
    }

    // The ways that the call is written: a form of a class body, what the text or the session defines, or a special form.
    private IReadOnlyList<CallSignature> WaysOf(string text, Node list, string name, CallSignature? own)
    {
        if (FormHelp.MemberForm(text, list) is { } member) return CallSignature.ReadAll(member.Signature);
        if ((own ?? RequiredOrSession(text, name)) is { } function) return [function];
        return evaluator.FormOf(name) is { } form ? form.Signatures : [];
    }

    // How a function of that name is written: one that the text requires, or one that the session has.
    private CallSignature? RequiredOrSession(string text, string name)
    {
        if (RequiredLibraries.In(text).GetValueOrDefault(name)?.SignatureAs(name) is { } required) return required;
        return evaluator.FormOf(name) is null && evaluator.SignaturesOf(name) is [var way, ..] ? way with { Name = name } : null;
    }

    // The parameters as written, but for what describes an &key one.
    private static IEnumerable<string> Undescribed(IEnumerable<Node> parameters, Func<Node, string> word)
    {
        var keys = false;
        foreach (var node in parameters)
        {
            var type = node.Children is [.., var keyword, var written] && word(keyword) == ":type"
                // A string is no type: it describes an option whose default is :type.
                && written.Kind != NodeKind.String ? word(written) : null;
            var parts = type is null ? node.Children : [.. node.Children.SkipLast(2)];
            if (parts is [var name, var fallback, { Kind: NodeKind.String }] && (keys || type is not null))
            {
                var bare = word(fallback) == "nil" ? word(name) : $"({word(name)} {word(fallback)})";
                yield return type is null ? bare
                    : word(fallback) == "nil" ? $"({word(name)} :type {type})" : $"({word(name)} {word(fallback)} :type {type})";
            }
            else yield return word(node);
            keys |= word(node) == "&key";
        }
    }

    // The signature of a function or macro that the text defines at its top level.
    internal static CallSignature? DefinedIn(string text, Syntax syntax, string name)
    {
        foreach (var form in syntax.Top.Where(n => n.Kind == NodeKind.List))
            if (DistinctTypes.Signature(text, form, name) is { } distinct)
                return distinct;
            else if ((TextDefinition.Case(text, form, name) ?? TextDefinition.Of(text, form)) is { } definition
                && text[definition.Name.Start..definition.Name.End] == name)
                return SignatureOf(name, text, definition);
        return ProtocolText.Find(text, syntax, name)?.Signature;
    }

    internal static CallSignature SignatureOf(string name, string text, TextDefinition.Found definition)
    {
        var signature = Ruled(CallSignature.Of(
            name, // A case of a union ends its fields at :as, which says what it makes.
            Undescribed(definition.Parameters.Children.Skip(definition.Skip)
                .TakeWhile(node => text[node.Start..node.End] != ":as"), node => text[node.Start..node.End])),
            text, definition.Parameters);
        var form = definition.Parameters.Parent;
        var word = form is { Head: { } head } ? Evaluator.Unprefixed(text[head.Start..head.End]) : "";
        // What a macro, a record and the like are called with is not a function of the program's to declare.
        var named = new Lazy<Func<Symbol, TypeExpr>>(() => TextTypes.Named(text));
        if (word is "defmacro" or "defpattern" or "defrecord" or "defunion" or "defgeneric" or "defserver")
            return ComputedTypes.Resolve(
                word == "defmacro" ? signature.Returning(ResultWritten(text, definition)) : signature, named);
        var result = ResultWritten(text, definition);
        var written = definition.Name.Start;
        while (written < text.Length && !Highlighter.EndsName(text, written)) written++;
        return ComputedTypes.Resolve(signature.Returning(result) with
        {
            IsFunction = true, CanDeclareResult = result is null, IsAwaited = DefinitionHeads.IsAsync(word),
            TypeVariables = GenericName.Split(text[definition.Name.Start..written]).Variables
        }, named);
    }

    // The type after :returns as it is written, or null where there is none or it is still being typed.
    private static TypeExpr? ResultWritten(string text, TextDefinition.Found definition)
    {
        if (TextDefinition.Returns(text, definition.Parameters) is not { } written) return null;
        try
        {
            return Parser.ParseAll(text[written.Start..written.End]) is [var type]
                ? TypeSyntax.Read(TypeSyntax.Undescribed(type))
                : null;
        }
        catch (Exception e) when (e is ParseException or EvalException)
        {
            return null;
        }
    }

    // The rules that the text declares after the parameters. A rule that is half-written or wrong is left out.
    private static CallSignature Ruled(CallSignature signature, string text, Node parameters)
    {
        if (parameters.Parent is not { } definition
            || definition.Children.FirstOrDefault(c => c.Start >= parameters.End
                && DeclaredRules.IsDeclaration(text, c)) is not { } node
            || HalfWritten.Forms(text, node.Start, node.End) is not [List declaration]
            || !DeclaredRules.IsDeclaration(declaration))
            return signature;

        var names = signature.Parameters.Select(p => (p.Name, p.Kind != ParameterKind.Positional, p.Kind == ParameterKind.Rest)).ToList();
        var rules = new List<ArgumentRule>();
        foreach (var rule in declaration.Rest)
        {
            try
            {
                rules.AddRange(DeclaredRules.Read(BindingList.Build([declaration.First, rule], default), names)
                    .Select(r => DeclaredRules.MarkEnums(r, (parameter, _) => IsEnum(parameter))));
            }
            catch (EvalException)
            {
                // Said where the function is defined.
            }
        }

        return signature with { Rules = rules };

        bool IsEnum(string parameter) =>
            signature.Parameters.FirstOrDefault(p => p.Name.TrimEnd() == parameter)?.Type is { } written
            && ValueHelp.IsEnum(text, written);
    }

    // Parameters as words, with "&" joined to the name after it.
    internal static List<string> Join(IEnumerable<string> words)
    {
        var joined = new List<string>();
        var rest = false;
        foreach (var word in words)
        {
            if (rest) joined[^1] += " " + word;
            else joined.Add(word);
            rest = word == "&" && !rest;
        }

        return joined;
    }
}
