using Lispish.LanguageServer;
namespace Lispish;

/// <summary>
/// What could be typed at the cursor: any of the items, in place of the text from Start to the cursor. Each item may
/// have a description, in the same order, to say what it is.
/// </summary>
public sealed record Completions(int Start, IReadOnlyList<string> Items, IReadOnlyList<string?>? Details = null,
    IReadOnlyList<string?>? Kinds = null, bool Exclusive = false)
{
    /// <summary>
    /// What the item is: function, macro, special-form, value, generic, protocol, record-type, built-in-type, class, member,
    /// namespace, type or command; null if nothing is known of it.
    /// </summary>
    public string? Kind(int index) => Kinds is not null && index < Kinds.Count ? Kinds[index] : null;

    /// <summary>What the item is, or null if nothing is known of it.</summary>
    public string? Detail(int index) => Details is not null && index < Details.Count ? Details[index] : null;

    public static Completions None { get; } = new(0, []);
}

/// <summary>
/// What is written about a name: how it is called, what kind it is (as <see cref="Completions.Kind"/> gives it), what it
/// does and a call that shows its use. Only the kind is always there.
/// </summary>
public sealed record NameHelp(string? Signature, string Kind, string? Doc, string? Example)
{
    /// <summary>The line of the text that binds or defines the name, counted from 1; null if the text does neither.</summary>
    public int? Line { get; init; }

    /// <summary>Why the name is not one to write any more; null for a name that is current.</summary>
    public Retirement? Retired { get; init; }

    /// <summary>What is said of the types, such as what a call returns; null if nothing.</summary>
    public string? Types { get; init; }
}

/// <summary>Suggests how to finish the name being typed, in source that may well be unfinished.</summary>
public sealed partial class Completer(Evaluator evaluator)
{
    /// <summary>The type names that the files which the text requires give to types, each with what it stands for.</summary>
    internal IReadOnlyDictionary<string, string> Imported { get; init; } = new Dictionary<string, string>();

    private readonly FormRegistry? _given;

    /// <summary>The forms there are, and the shapes of the macros that the text may call.</summary>
    internal FormRegistry Forms
    {
        get => _given ?? evaluator.EditingForms;
        init => _given = value;
    }

    // A type's name with the aliases in it expanded: those the text imports, or has from what it requires, and then
    // those the session has. Nothing is run, so what a macro or a function imports is not known.
    private string ExpandAlias(string name, string text)
    {
        var scope = new Environment();
        foreach (var (alias, type) in Imported) scope.DefineAlias(alias, type);
        foreach (var form in Syntax.Of(text).Top)
        foreach (var (written, type) in TypeAliases.In(text, form))
            TypeAliases.Define(scope, text[written.Start..written.End], type);

        return evaluator.ExpandGlobalAliases(Evaluator.ExpandAliases(name, scope));
    }

    private static readonly string[] ReplCommands = ["clear", "exit", "in-module", "more", "quit"];

    /// <param name="all">Whether to offer every name when none has been started, as for a key that asks for them.</param>
    public Completions Complete(string text, int cursor, bool all = false)
    {
        cursor = Math.Clamp(cursor, 0, text.Length);
        // Inside the braces of a template, what is written is code, so it is completed as code is.
        if (InTemplate(text, cursor) is { } code) return code.Length == 0 ? Completions.None : Complete(code, cursor, all);

        var start = SourceReaders.Of(text).NameStart(cursor);
        // A ? before a name gives nil if it is nil, so it is not part of what is being completed.
        if (start < cursor && text[start] == '?') start++;

        if (MetaKeyCompletions(text, start, cursor) is { } keys) return keys;

        var inCode = !(cursor > 0 && Highlighter.Classify(text[..cursor])[cursor - 1] is Style.Text or Style.Comment);
        if (inCode && AskedCompletions(text, start, cursor) is { Items.Count: > 0 } asked) return asked;

        if (inCode && FromTypes(text, start, cursor) is { } fromTypes) return fromTypes;

        if (inCode && TypedCompletions(text, start, cursor) is { } typedPlace)
            return typedPlace;

        if (FrameColumns(text, start, cursor) is { Items.Count: > 0 } columns) return columns;

        if (start < cursor && text[start] == ':' && !text[start..cursor].Skip(1).Contains(':')) return Keywords(text, start, cursor);

        // Where a type is written, types are what is offered; a call that gives one is completed as any call is.
        if (!text[start..cursor].Contains(':') && !text[start..cursor].Contains('/') && !text[start..cursor].Contains('.') && IsTypePlace(text, start) is { } typeKind)
            return Types(text, start, cursor, typeKind) with { Exclusive = true };

        if (!text[start..cursor].Contains('/') && !text[start..cursor].Contains(':') && InheritedCompletions(text, start, cursor) is { Items.Count: > 0 } inherited)
            return inherited;

        // Where a member of a class could be written, its forms are what is offered.
        if (!text[start..cursor].Contains('/') && !text[start..cursor].Contains(':') && MemberFormsAt(text, Syntax.Of(text), start, cursor) is { Count: > 0 } members)
            return Matching(start, text[start..cursor], members.Select(m => m.Head).Where(h => !h.StartsWith(':')).Concat(start == cursor ? members.Select(m => m.Head).Where(h => h.StartsWith(':')) : []),
                name => members.First(m => m.Head == name).Signature, _ => "member-form") with { Exclusive = true };

        // Where a member of a class could be written, with no bracket typed yet, each form is offered with its bracket.
        if (start == cursor && cursor > 0 && SourceReading.At(text, cursor - 1).IsBlank(text[cursor - 1]) && CompletionScope.Around(Syntax.Of(text), cursor) is [.., var within])
        {
            var offered = (BodyAround(text, Syntax.Of(text), cursor) ?? []).ToDictionary(m => "(" + m.Head, m => (m.Signature, Kind: "member-form"));
            foreach (var member in Missing(text, within).Where(m => m.Kind == MemberKind.Method))
                offered.TryAdd("(" + member.Name, (member.Written, "member"));
            if (offered.Count > 0)
                return Matching(start, "", offered.Keys, name => offered[name].Signature, name => offered[name].Kind) with { Exclusive = true };
        }

        var fittable = inCode && (start < cursor || cursor > 0 && char.IsWhiteSpace(text[cursor - 1]))
                              && (start == cursor || text[start] is not '#' && !char.IsAsciiDigit(text[start]));
        var fitting = fittable ? FittingNames(text, start, cursor) : [];
        // Before anything is typed, the names that fit the parameter are all that is offered.
        if (start == cursor && !all && fitting.Count > 0)
            return Matching(start, "", fitting, _ => null, _ => "local") with { Exclusive = true };

        // Numbers and characters are not names.
        if (start == cursor ? !all : text[start] is '#' || char.IsAsciiDigit(text[start])) return Completions.None;
        if (cursor > 0 && Highlighter.Classify(text[..cursor])[cursor - 1] is Style.Text or Style.Comment) return Completions.None;

        var token = text[start..cursor];
        if (!token.Contains('/') && Chain(text, start, cursor, token) is { } chain) return chain;

        var slash = token.IndexOf('/');
        // Before an alias of a module, what it exports. Where it is no alias, the slash is part of a name, as in flow/map.
        if (slash > 0)
        {
            var required = RequiredLibraries.In(text);
            var prefix = token[..(slash + 1)];
            // Whole names, as the language server offers them.
            if (required.Keys.Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).ToList() is { Count: > 0 } qualified)
                return Matching(start, token, qualified, name => DetailOf(name, required[name]), name => required[name].Kind);
        }
        if (slash > 0 && evaluator.ExportsOfAlias(token[..slash]).ToList() is { Count: > 0 } exported)
            return Matching(start + slash + 1, token[(slash + 1)..], exported, kind: _ => "function");

        var colon = token.IndexOf(':');
        if (colon >= 0) return Members(text, start + colon + 1, token[..colon], token[(colon + 1)..]);

        var dot = token.LastIndexOf('.');
        if (dot >= 0)
        {
            var children = DotNet.Children(token[..dot]);
            // Defined names may have dots too. If any fits, whole names are offered, .NET ones among them.
            var dotted = evaluator.GlobalNames()
                .Where(n => n.StartsWith(token, StringComparison.OrdinalIgnoreCase))
                .ToList();
            string? KindOfChild(string name, string parent) => DotNet.TryFindType($"{parent}.{name}", out _) ? "type" : "namespace";
            return dotted.Count == 0
                ? Matching(start + dot + 1, token[(dot + 1)..], children, kind: child => KindOfChild(child, token[..dot]))
                : Matching(start, token, dotted.Concat(children.Select(child => token[..(dot + 1)] + child)), Describe,
                    name => evaluator.Describe(name) is var (kind, _) ? kind : KindOfChild(name[(dot + 1)..], token[..dot]));
        }

        // A REPL command is only recognised when it is the whole line.
        var written = Written(text, Syntax.Of(text), start, Forms);
        // What the forms around the cursor bind hides a name of the same spelling that is defined.
        foreach (var local in NearestLocals(text, cursor, start))
            written[local.Name] = (local.Detail, "local", null);
        foreach (var (name, export) in RequiredLibraries.In(text).Where(r => !r.Key.Contains('/')))
            written.TryAdd(name, (DetailOf(name, export), export.Kind, null));
        // Where a clause of the form around could be started, its word is offered.
        foreach (var (word, clause) in ClauseWordsAt(text, start)) written[word] = (clause, "member-form", null);
        var global = evaluator.GlobalNames().Where(n => !evaluator.IsRemovedName(n));
        var names = text[..start].Trim() == "(" ? global.Concat(ReplCommands) : global;
        names = names.Concat(written.Keys).Concat(DotNet.Children(""));
        var deprecated = DeprecationsIn(text);
        bool IsRetired(string name) => written.ContainsKey(name) ? deprecated.ContainsKey(name) : evaluator.RetirementOf(name) is not null;
        return Matching(start, token, names, name => written.TryGetValue(name, out var line) ? line.Detail : Describe(name),
            name => written.TryGetValue(name, out var line) ? line.Kind
                : ReplCommands.Contains(name) && evaluator.Describe(name) is null ? "command"
                : evaluator.Describe(name) is var (kind, _) ? kind
                : "namespace",
            // Locals, then what the text defines, then the rest. Deprecated names come after those, and helpers,
            // whose names start with %, last of all.
            name => fitting.Contains(name) ? -1
                : written.TryGetValue(name, out var line) && line.Kind == "local" ? 0
                : name.StartsWith('%') ? 4
                : IsRetired(name) ? 3
                : written.ContainsKey(name) ? 1
                : 2);
    }

    // Keywords of macros, which are written in the macro's own code and so are not in its signature.
    internal static readonly Dictionary<string, string[]> MacroKeywords = new()
    {
        ["match"] = [":when", ":else"],
    };

    private static readonly string[] Paging = ["match", "skip", "limit"];

    // The options of the queries, whose signatures write them as [option...].
    private static IEnumerable<string> QueryKeywords(string text, Node form, string word) => (word switch
    {
        "names" => [.. Evaluator.Kinds, .. Paging, "meta", "accepting", "returning"],
        "types" when form.Children is [_, var space, ..] && DotNet.Children(text[space.Start..space.End]).Count > 0 =>
            [.. TypesForm.DotNetKinds, "recursive", "implementing", "with", .. Paging],
        "types" => [.. TypesForm.Kinds, "implementing", "with", "recursive", .. Paging],
        "namespaces" => ["recursive", .. Paging],
        "reflect" => ["static", "instance", "all", .. Paging],
        "meta-keys" => Evaluator.MetaTargets,
        _ => Array.Empty<string>()
    }).Select(k => ":" + k);

    // The keywords that could be meant: those the forms around the cursor take, and those written elsewhere in the text.
    private Completions Keywords(string text, int start, int cursor)
    {
        var syntax = Syntax.Of(text);
        var offered = new Dictionary<string, string?>();
        var given = new HashSet<string>();
        // The options of the call being written come first, each with how it is written.
        var call = Signatures.At(text, cursor);
        if (call is not null)
        {
            var innermost = CompletionScope.Around(syntax, cursor).LastOrDefault(n => n.Kind == NodeKind.List);
            var written = innermost?.Children.Where(c => c.Kind == NodeKind.Atom && c.Start != start)
                .Select(c => text[c.Start..c.End]).ToHashSet() ?? [];
            foreach (var (from, to) in call.Parameters)
                if (call.Label[from..to] is ['[', ':', ..] option && option.IndexOf(' ') is var space and > 0)
                {
                    if (innermost?.Start == call.Start && written.Contains(option[1..space])) given.Add(option[1..space]);
                    else offered.TryAdd(option[1..space], option);
                }
        }
        foreach (var form in CompletionScope.Around(syntax, cursor).AsEnumerable().Reverse())
        {
            if (form is not { Head: { } head }) continue;
            var word = text[head.Start..head.End];
            // What a form is written with follows from its signature, which a special form cannot be without.
            var signature = FormsInText.Of(text, Forms, Syntax.Of(text)).Find(word) is { FromMacro: true } macro ? macro.Signature : evaluator.FormOf(word)?.Signature ?? (evaluator.Describe(word) is (_, { } written) ? written : null);
            if (signature is not null)
                foreach (var keyword in FormHelp.KeywordsIn(signature)) offered.TryAdd(keyword, null);
            foreach (var member in FormHelp.MembersOf(text, form).Where(m => m.Head.StartsWith(':'))) offered.TryAdd(member.Head, member.Signature);
            foreach (var keyword in MacroKeywords.GetValueOrDefault(word, [])) offered.TryAdd(keyword, null);
            foreach (var keyword in QueryKeywords(text, form, word)) offered.TryAdd(keyword, null);
            // The targets of a metadata key, in the set that :on takes.
            if (word == "defmeta" && form.Children.Any(c => text[c.Start] == '#' && c.Start < start && start < c.End))
                foreach (var target in Evaluator.MetaTargets) offered.TryAdd(":" + target, null);
        }

        void Gather(IEnumerable<Node> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.IsContainer) Gather(node.Children);
                else if (node.Kind == NodeKind.Atom && node.Start != start && node.End - node.Start > 1 && text[node.Start] == ':')
                    offered.TryAdd(text[node.Start..node.End], null);
            }
        }

        Gather(syntax.Top);
        // A field is read by its name, and named to with.
        var readsField = start > 0 && text[start - 1] == '(';
        if (readsField || CompletionScope.Around(syntax, cursor) is [.., { Head: { } inner }] && text[inner.Start..inner.End] == "with")
        {
            foreach (var (record, field) in FieldsWritten(text, syntax.Top).Concat(evaluator.RecordFields()))
                offered.TryAdd(":" + field, "field of " + record);
            foreach (var (owner, key) in ShapeKeysWritten(text, syntax)) offered.TryAdd(":" + key, "key of " + owner);
        }
        return Matching(start, text[start..cursor],
            offered.Keys.Where(k => !given.Contains(k) && call?.Excluded?.Contains(k[1..]) != true), name => offered[name],
            _ => "keyword");
    }

    // The fields of the records that the text defines, which need not have been run.
    private static IEnumerable<(string Record, string Field)> FieldsWritten(string text, IEnumerable<Node> nodes)
    {
        foreach (var node in nodes)
        {
            if (!node.IsContainer) continue;
            // A (:meta ...) or (:members ...) is no vector of fields, and no case.
            var parts = node.Children
                .Where(c => c.Children is not [var said, ..] || text[said.Start..said.End] is not (":meta" or ":members"))
                .ToList();
            var word = parts is [{ Kind: NodeKind.Atom } first, { Kind: NodeKind.Atom } second, ..]
                ? (Head: text[first.Start..first.End], Name: text[second.Start..second.End])
                : default;
            if (word.Head == "defrecord" && parts.Skip(2).FirstOrDefault(p => p.IsContainer) is { } fields)
                foreach (var field in fields.Children)
                    if (NameOfField(field) is { } name) yield return (word.Name, name);

            if (DistinctTypes.Is(text, node))
                yield return (word.Name, "value");

            if (word.Head == "defunion")
                foreach (var each in parts.Skip(2).Where(p => p.IsContainer && p.Children.Count > 0))
                    foreach (var field in each.Children.Skip(1).TakeWhile(f => text[f.Start..f.End] != ":as"))
                        if (field.Children is not [var said, ..] || text[said.Start..said.End] != ":meta")
                        if (NameOfField(field) is { } name) yield return (text[each.Children[0].Start..each.Children[0].End], name);

            foreach (var found in FieldsWritten(text, parts)) yield return found;
        }

        string? NameOfField(Node field)
        {
            var written = field.IsContainer ? field.Children.FirstOrDefault() : field;
            return written is { Kind: NodeKind.Atom } && text[written.Start] != ':' ? text[written.Start..written.End] : null;
        }
    }

    // The forms that can be written where a list's first word is being typed, if that list is in a class body.
    private static IReadOnlyList<FormHelp.Member>? MemberFormsAt(string text, Syntax syntax, int start, int cursor)
    {
        var chain = CompletionScope.Around(syntax, cursor);
        if (chain.Count < 2) return null;
        var form = chain[^1];
        if (form.Kind != NodeKind.List || (form.Children.Count > 0 ? form.Children[0].Start != start : form.Start != cursor - 1 || start != cursor)) return null;
        return FormHelp.MembersOf(text, chain[^2]);
    }

    // The clauses of the form that a list being started at the offset is written in, each with how it is written.
    private IEnumerable<(string Word, string Written)> ClauseWordsAt(string text, int start)
    {
        if (start == 0 || text[start - 1] != '(') return [];
        var chain = CompletionScope.Around(Syntax.Of(text), start);
        if (chain.Count < 2 || chain[^2].Children is not [{ Kind: NodeKind.Atom } head, ..]
            || FormsInText.Of(text, Forms, Syntax.Of(text)).Find(text[head.Start..head.End])?.Described is not { Parts: var parts })
            return [];
        return parts.Where(p => p.Placement == PartPlacement.Clause)
            .Select(p => (p.Name, NativeSignature.Render(p with { Optional = false, Repeats = false })));
    }

    // Whether the token starting at the offset is where a type is written: a parameter of a form that is a type, or the type
    // of a parameter of a method or an exception, which is written after its name.
    private FormHelp.TypeKind? IsTypePlace(string text, int start)
    {
        var chain = CompletionScope.Around(Syntax.Of(text), start == 0 ? 0 : start);
        if (chain.Count == 0) return null;
        var form = chain[^1];
        if (form.Children.Count == 0 || form.Children[0].Kind != NodeKind.Atom) return null;
        var index = form.Children.Count(c => c.End <= start);
        if (index == 0) return null;
        string Word(Node node) => text[node.Start..node.End];

        // (name Type) in the parameters of a method, a static method, a constructor, or the fields of an exception.
        if (index == 1 && form.Parent is { Parent: { } owner } parameters && owner.Children is [{ Kind: NodeKind.Atom } ownerHead, ..])
        {
            var kind = FormHelp.MemberForm(text, owner)?.Head ?? Word(ownerHead);
            if (kind is "method" or "static" && owner.Children.Count > 2 && owner.Children[2] == parameters
                || kind == "constructor" && owner.Children.Count > 1 && owner.Children[1] == parameters
                || kind == "defexception" && owner.Children.IndexOf(parameters) >= 2)
                return FormHelp.TypeKind.Any;
        }

        var word = Word(form.Children[0]);

        // The first list of a mutable-dict may give the types of its keys and values: the second is written after the first.
        if (index == 1 && form.Parent is { } dict && dict.Children is [{ Kind: NodeKind.Atom } dictHead, _, ..] && dict.Children[1] == form
            && Word(dictHead) == "mutable-dict" && evaluator.FormOf("mutable-dict")!.Types.Contains("ValueType")
            && DotNet.KeywordNames.Contains(word))
            return FormHelp.TypeKind.Any;

        if (form.Kind != NodeKind.List) return null;
        var member = FormHelp.MemberForm(text, form)
            ?? (form.Parent is { } around ? FormHelp.MembersOf(text, around).FirstOrDefault(m => m.Head == word) : null);
        var special = member is null ? evaluator.FormOf(word) : null;
        var signature = member?.Signature ?? special?.Signature;
        if (signature is null) return null;
        var declared = member?.Types ?? special!.Types;

        // A keyword of the form that is followed by a type, as :base is in (defexception Name [:base Type] (field...)).
        if (index >= 2 && form.Children[index - 1] is { Kind: NodeKind.Atom } option && Word(option).StartsWith(':'))
        {
            var typed = System.Text.RegularExpressions.Regex.Match(signature, System.Text.RegularExpressions.Regex.Escape(Word(option)) + @"\s+([A-Za-z]+)");
            if (typed.Success && FormHelp.TypeOf(typed.Groups[1].Value, declared) is { } afterKeyword) return afterKeyword;
        }

        var ways = CallSignature.ReadAll(signature).Select(s => s.Words.ToList()).ToList();
        var firstIsList = form.Children.Count > 1 && index > 1 && form.Children[1].Kind == NodeKind.List;
        var chosen = ways.FirstOrDefault(w => w.Count > 0 && w[0].StartsWith('(') == firstIsList) ?? ways.FirstOrDefault();
        if (chosen is null) return null;
        var at = index - 1;
        if (at >= chosen.Count) at = FormHelp.Repeats(chosen) ? chosen.Count - 1 : -1;
        return at >= 0 ? FormHelp.TypeOf(chosen[at], declared) : null;
    }

    // The types that could be written: those the text defines, those the session has, the C# names, and the namespaces that hold the rest.
    private Completions Types(string text, int start, int cursor, FormHelp.TypeKind kind = FormHelp.TypeKind.Any)
    {
        var written = Written(text, Syntax.Of(text), start, Forms).Where(w => kind switch
            {
                FormHelp.TypeKind.Class => w.Value.Kind is "class" or "record-type",
                FormHelp.TypeKind.Interface => w.Value.Kind is "protocol",
                _ => w.Value.Kind is "class" or "record-type" or "protocol"
            }).ToDictionary(w => w.Key, w => w.Value);
        var known = evaluator.TypeNamesInScope().ToDictionary(t => t.Name, t => t.Kind);
        var own = evaluator.ProgramTypesInScope().Select(t => t.Name).ToHashSet();
        if (kind == FormHelp.TypeKind.Any)
            foreach (var name in own) known.TryAdd(name, "type");
        var builtIn = kind == FormHelp.TypeKind.Interface ? [] : BuiltInType.All.Keys.Where(n => n != "nil").ToHashSet();
        var roots = DotNet.Children("").ToHashSet();
        IEnumerable<string> names = [.. written.Keys, .. known.Keys, .. builtIn, .. roots];
        return Matching(start, text[start..cursor], names,
            name => written.TryGetValue(name, out var line) ? line.Detail : TypeHelp.DocOf(name),
            name => written.TryGetValue(name, out var line) ? line.Kind : known.TryGetValue(name, out var kind) ? kind
                : builtIn.Contains(name) ? "built-in-type" : "namespace",
            name => written.ContainsKey(name) || own.Contains(name) || known.ContainsKey(name) && evaluator.TakenInSession(name) ? 0
                : FirstTypes.Contains(name) ? 1
                : CommonTypes.Contains(name) ? 2
                : builtIn.Contains(name) ? 3
                : known.ContainsKey(name) ? 5
                : 6);
    }

    // The types that are offered before the other built-in ones, and those that come next.
    private static readonly HashSet<string> FirstTypes = ["String", "Integer", "Boolean"];

    private static readonly HashSet<string> CommonTypes = ["Number", "Double", "Keyword", "List", "Vector", "Map"];

    // The forms that could be written next, if the cursor is between the parts of a class body, past its name.
    private static IReadOnlyList<FormHelp.Member>? BodyAround(string text, Syntax syntax, int cursor)
    {
        var chain = CompletionScope.Around(syntax, cursor);
        if (chain.Count == 0 || chain[^1] is not { Head: { } head } body) return null;
        var members = FormHelp.MembersOf(text, body);
        var named = text[head.Start..head.End] is "defclass" or "definterface";
        return members.Count > 0 && body.Children.Count(c => c.End <= cursor) >= (named ? 2 : 1) ? members : null;
    }

    // What the text itself defines at its top level, by name, with the first line of each form. This holds even where the
    // text does not parse, and the name being typed is not counted. Later forms win over earlier ones.
    private static Dictionary<string, (string Detail, string Kind, Node? Form)> Written(string text, Syntax syntax, int typing, FormRegistry forms)
    {
        var found = new Dictionary<string, (string, string, Node?)>();
        var seen = FormsInText.Of(text, forms, syntax);
        foreach (var form in syntax.Top)
        foreach (var (name, kind) in Defining.In(text, form, seen))
            if (name.Start != typing)
                found[text[name.Start..name.End]] = (FirstLineOf(text, form),
                    KindName(DistinctTypes.Is(text, form) ? DefinitionKind.Record : kind), form);
        return found;
    }

    private static string KindName(DefinitionKind kind) => kind switch
    {
        DefinitionKind.Function => "function",
        DefinitionKind.Macro => "macro",
        DefinitionKind.Generic or DefinitionKind.Method => "generic",
        DefinitionKind.Record => "record-type",
        DefinitionKind.Class or DefinitionKind.TypeAlias => "class",
        DefinitionKind.Interface => "protocol",
        _ => "value"
    };

    private static string FirstLineOf(string text, Node form)
    {
        if (TextDefinition.Header(text, form) is { } header) return header;
        var line = text[form.Start..Math.Min(form.End, text.Length)];
        var newline = line.IndexOf('\n');
        return (newline < 0 ? line : line[..newline]).TrimEnd();
    }

    /// <summary>
    /// All there is to say of a name: how it is written, what kind it is and then its doc. The text may define it, in which
    /// case its first line is given. Null if nothing is known of the name.
    /// </summary>
    public string? Documentation(string name, string? text = null)
    {
        if (Help(name, text) is not { } help) return null;
        var written = help.Signature ?? help.Kind.Replace('-', ' ');
        var retired = help.Retired is { } why ? $"\n\n{char.ToUpperInvariant(why.Status[0])}{why.Status[1..]}: {why.Advice}" : "";
        return $"{written}\n{help.Kind}{retired}" + (help.Doc is { } doc ? $"\n\n{doc}" : "") + (help.Types is { } types ? $"\n\n{types}" : "");
    }

    /// <summary>
    /// The parts of what is written about a name, for a host that lays them out itself; null if nothing is known of the
    /// name. A name that the text defines is described from the text, without running it. With a cursor, a name that is
    /// bound around it is described by the line that binds it.
    /// </summary>
    public NameHelp? Help(string name, string? text = null, int? cursor = null)
    {
        if (text is not null && cursor is { } on && TypedHelp(name, text, Math.Clamp(on, 0, text.Length)) is { } typed) return typed;
        if (text is not null && cursor is { } at && LocalHelp(name, text, Math.Clamp(at, 0, text.Length)) is { } local) return local;
        if (text is not null && Written(text, Syntax.Of(text), -1, Forms).TryGetValue(name, out var defined))
            return new(defined.Detail, defined.Kind, DocOf(text, defined.Form!), null)
            {
                Line = LineOf(text, defined.Form!.Start),
                Types = SignatureHelper.DefinedIn(text, Syntax.Of(text), name)
                    ?.WorkedBy(() => (Worked ?? SignatureHelper.WorkedAlone(evaluator))(text, name))
                    .TypeNote(),
                Retired = DeprecationsIn(text).GetValueOrDefault(name)?.Retirement()
            };
        if (text is not null && RequiredLibraries.In(text).GetValueOrDefault(name) is { } export)
        {
            var required = export.SignatureAs(name);
            return new(required?.ToString(), export.Kind, export.Doc, null) { Types = required?.TypeNote() };
        }
        if (text is not null && ProtocolText.Find(text, Syntax.Of(text), name) is { } declared)
            return new(declared.Signature.ToString(), "generic", declared.Signature.Doc, null)
            {
                Types = declared.Signature.TypeNote()
            };
        if (evaluator.Describe(name) is not var (kind, signature)) return null;
        return new(signature ?? evaluator.FormOf(name)?.Signature, kind, evaluator.DocOf(name), evaluator.ExampleOf(name))
        {
            Retired = evaluator.RetirementOf(name),
            Types = evaluator.TypeNoteOf(name)
        };
    }

    private IReadOnlyDictionary<string, Deprecation> DeprecationsIn(string text) => Deprecation.In(
        Syntax.Of(text).Top
            .Where(n => n is { Head: { } head } && text[head.Start..head.End] == "deprecate")
            .SelectMany(n => HalfWritten.Forms(text, n.Start, n.End) ?? []));

    private static string? DocOf(string text, Node definition) =>
        HalfWritten.Forms(text, definition.Start, definition.End) is [List form]
            ? TextDefinition.Doc(form)
            : null;

    private NameHelp? LocalHelp(string name, string text, int cursor)
    {
        // Around a template the other text is blank, and offsets are kept, so the line is taken from what was written.
        var written = text;
        if (InTemplate(text, cursor) is { Length: > 0 } code) text = code;
        var start = SourceReaders.Of(text).NameStart(cursor);
        foreach (var local in NearestLocals(text, cursor, start))
        {
            if (local.Name == name) return Described(local.Detail, written, local.At.Start);
        }

        return null;
    }

    // What is said of a local, of which the line that binds it is the example.
    private static NameHelp Described(string binding, string text, int declaration)
    {
        var from = text.LastIndexOf('\n', declaration) + 1;
        var end = text.IndexOf('\n', declaration);
        return new(null, "local", $"A {binding}.", text[from..(end < 0 ? text.Length : end)].Trim()) { Line = LineOf(text, declaration) };
    }

    // The local declared at an offset, unless it is a definition, which is described as others are. The bindings are asked
    // for from the end of each form around the declaration, innermost first, as a name is only in scope after it.
    internal NameHelp? LocalDeclaredAt(string text, int declaration)
    {
        var syntax = Syntax.Of(text);
        var binding = CompletionScope.Around(syntax, declaration).AsEnumerable().Reverse()
            .SelectMany(form => CompletionScope.Locals(text, syntax, form.End - 1, -1, Forms))
            .Where(local => local.At.Start == declaration)
            .Select(local => local.Detail)
            .FirstOrDefault();
        return binding is null or CompletionScope.DefinedAround ? null : Described(binding, text, declaration);
    }

    // One binding for each name: the one that the cursor sees.
    private IEnumerable<CompletionScope.Local> NearestLocals(string text, int cursor, int typing) =>
        CompletionScope.Locals(text, Syntax.Of(text), cursor, typing, Forms).DistinctBy(l => l.Name);

    private static int LineOf(string text, int offset) => new TextIndex(text).PositionOf(offset).Line + 1;

    // What a name at the top level is, in a few words: the parameters of a function, and otherwise its kind.
    private string? Describe(string name)
    {
        if (ReplCommands.Contains(name) && evaluator.Describe(name) is null) return "REPL command";
        if (evaluator.Brief(name) is not { } brief) return null;
        return WithDoc(brief, evaluator.DocOf(name));
    }

    private static string WithDoc(string brief, string? doc) =>
        doc is not null && FirstLine(doc) is { Length: > 0 } line ? $"{brief} - {line}" : brief;

    private static string DetailOf(string name, RequiredLibraries.Export export) =>
        export.SignatureAs(name) is { } signature ? WithDoc(signature.ToString(), export.Doc) : export.Kind.Replace('-', ' ');

    private static string FirstLine(string doc) => doc.TrimStart().Split('\n')[0].Trim();

    private Completions Members(string text, int start, string typeName, string typed)
    {
        // Only what could be a type's name is looked up, as .NET throws for some other text, such as "a[".
        // An alias that another module gives to a type has a slash.
        var isName = Imported.ContainsKey(typeName)
            || typeName.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '<' or '>' or ',');
        if (typed.Contains(':') || !isName) return Completions.None;
        return DotNet.TryFindType(ExpandAlias(typeName, text), out var type)
            ? Matching(start, typed, DotNet.StaticMemberNames(type), name => StaticDetail(type, name), _ => "member")
            : Matching(start, typed, StaticsWritten(text, Syntax.Of(text), ExpandAlias(typeName, text)), kind: _ => "member");
    }

    // The static members of a class that the text defines.
    private static IEnumerable<string> StaticsWritten(string text, Syntax syntax, string className)
    {
        foreach (var form in syntax.Top.Where(n => n.Kind == NodeKind.List))
        {
            if (form.Children is not [{ Kind: NodeKind.Atom } head, { Kind: NodeKind.Atom } name, ..]
                || text[head.Start..head.End] != "defclass" || text[name.Start..name.End] != className)
                continue;
            foreach (var member in form.Children.Skip(2).Concat(form.Children.Skip(2).Where(m => m.Kind == NodeKind.List).SelectMany(m => m.Children)))
                if (member is { Head: { } kind, Children: [_, { Kind: NodeKind.Atom } member1, ..] } && text[kind.Start..kind.End] == "static")
                    yield return text[member1.Start..member1.End];
        }
    }

    // The names that begin with what has been typed. There is nothing to add if the only one has been typed in full.
    private static Completions Matching(int start, string typed, IEnumerable<string> names, Func<string, string?>? describe = null,
        Func<string, string?>? kind = null, Func<string, int>? rank = null)
    {
        string[] items =
        [
            .. names
                .Where(n => n.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                .Distinct()
                // What is nearer comes first, then what begins as typed, in the case typed, then by spelling.
                .OrderBy(n => rank?.Invoke(n) ?? 0)
                .ThenBy(n => n.StartsWith(typed, StringComparison.Ordinal) ? 0 : 1)
                .ThenBy(n => n, StringComparer.Ordinal)
        ];
        return items is [var only] && only == typed || items.Length == 0
            ? Completions.None
            : new(start, items, describe is null ? null : [.. items.Select(describe)], kind is null ? null : [.. items.Select(kind)]);
    }
}

/// <summary>Short marks for the kinds of what is suggested.</summary>
public static class CompletionKinds
{
    /// <summary>A letter or sign for the kind, and a dot for one that has none.</summary>
    public static string Mark(string kind) => kind switch
    {
        "function" or "generic" => "ƒ",
        "macro" => "m",
        "special-form" => "s",
        "value" => "v",
        "local" => "l",
        "keyword" => ":",
        "member" => ".",
        "record-type" => "r",
        "class" or "built-in-type" or "type" => "c",
        "protocol" => "i",
        "namespace" => "n",
        "command" => ">",
        _ => "·"
    };
}
