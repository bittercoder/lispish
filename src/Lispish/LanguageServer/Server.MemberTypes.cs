namespace Lispish.LanguageServer;

// What is declared within the members of records, unions, classes, reify and extend.
internal sealed partial class Server
{
    private static readonly HashSet<string> MemberForms =
        ["defrecord", "defunion", "defunion-types", "defclass", "definterface", "reify", "extend", "defendpoints"];

    /// <summary>A member that has a body, or a clause or declaration that is written as a call is and is none.</summary>
    /// <param name="Parameters">With the type written for each, or for a value that a setter is given.</param>
    /// <param name="Returns">The type that the body is written to give, or null.</param>
    private sealed record Member(
        List Written, IReadOnlyList<(Symbol Name, SExprBase? Type)> Parameters, SExprBase? Returns,
        IReadOnlyList<SExprBase> Body, bool HasSelf, string Name)
    {
        // Whether Returns is written in another file, where its place says nothing in this one.
        public bool ReturnsElsewhere { get; init; }

        // The class or interface whose :implements or :extends clause the member is written in, and for an accessor the
        // property that it is part of.
        public SExprBase? Base { get; init; }

        // The clause that the member is written in, where Base has become the type that a result was found on.
        public SExprBase? Clause { get; init; }
        public string? Property { get; init; }
    }

    /// <summary>The members of one form.</summary>
    /// <param name="Properties">The type written for each property and field.</param>
    /// <param name="Metadata">What is not code at all.</param>
    /// <param name="BaseCalls">The (:base ...) of each constructor, which is written as a key is read.</param>
    private sealed record Members(
        List Form, List<Member> All, Dictionary<string, SExprBase> Properties, List<List> Metadata, List<List> BaseCalls);

    private static Members MembersOf(List form)
    {
        var members = new Members(form, [], new(StringComparer.Ordinal), [], []);
        var word = ((Symbol)form.First).Name;
        var parts = form.Rest.ToArray();
        if (word == "extend")
        {
            foreach (var method in parts.Skip(2).OfType<List>().Where(m => m.Count >= 2))
                Add(method, 1, 2);
        }
        else if (word == "defendpoints")
        {
            // (verb route [parameter...] Return body...), where the return type may be left out. What an endpoint gives
            // is turned into a response, so the body is not held to it.
            foreach (var endpoint in parts.Skip(1).OfType<List>().Where(m => m.Count >= 3 && m.First is Symbol))
                Add(endpoint, 2, endpoint.Count > 4 && endpoint.ToArray()[3] is Symbol ? 4 : 3, self: false);
        }
        else
        {
            foreach (var part in parts.OfType<List>())
                if (!part.IsEmpty && (word is "defclass" or "reify" or "definterface" || part.First is KeywordValue))
                    Visit(part);
        }

        return members;

        void Add(List written, int parameters, int body, SExprBase? returns = null, bool self = true, SExprBase? value = null,
            SExprBase? inherits = null, string? property = null)
        {
            var items = written.ToArray();
            var declared = new System.Collections.Generic.List<(Symbol, SExprBase?)>();
            foreach (var parameter in parameters < items.Length ? BindingList.Items(items[parameters]) ?? [] : [])
            {
                var bare = MetaClause.Strip(parameter).Bare;
                if (bare is Symbol name) declared.Add((name, null));
                else if (bare is List { Count: >= 2, First: Symbol typed } pair)
                {
                    var type = TypeSyntax.IsAnnotated(pair) ? TypeSyntax.Split(pair).Type : pair[1];
                    declared.Add((typed, MetaClause.Is(type) ? null : type));
                }
            }

            if (value is not null && declared is [_, .., (var given, null)]) declared[^1] = (given, value);
            members.All.Add(new(written, declared, returns, [.. items.Skip(body).Where(i => !MetaClause.Is(i))], self,
                (items[0] is Symbol { Name: "method" or "static" } && items.Length > 1 ? items[1] : items[0]).ToSyntax())
                { Base = inherits, Property = property });
        }

        void Visit(List member, SExprBase? inherits = null)
        {
            if (MetaClause.Is(member))
            {
                members.Metadata.Add(member);
                return;
            }

            var items = member.ToArray();
            members.Metadata.AddRange(items.OfType<List>().Where(MetaClause.Is));
            items = [.. items.Where(i => !MetaClause.Is(i))];
            if (items.Length == 0) return;
            SExprBase? At(int index) => index < items.Length ? items[index] : null;
            switch ((items[0] as Symbol)?.Name)
            {
                case "method" when items.Length >= 3:
                    Add(member, 2, 4, At(3));
                    break;
                case "constructor":
                    Add(member, 1, 2);
                    members.BaseCalls.AddRange(items.Skip(2).OfType<List>()
                        .Where(b => b is { IsEmpty: false, First: KeywordValue { Name: "base" } }));
                    break;
                case "static" when items.Length >= 3:
                    Add(member, 2, 4, At(3), self: false);
                    break;
                case "property" or "event" or "field":
                    members.All.Add(new(member, [], null, [], false, ""));
                    if (items[0] is Symbol { Name: not "event" } && items.Length >= 3 && items[1] is Symbol name)
                        members.Properties[name.Name] = items[2];
                    var type = items[0] is Symbol { Name: "property" } && At(2) is not List { First: Symbol { Name: "get" or "set" or "init" } }
                        ? At(2)
                        : null;
                    foreach (var accessor in items.Skip(2).OfType<List>()
                                 .Where(a => a is { Count: >= 2, First: Symbol { Name: "get" or "set" or "init" or "add" or "remove" } }))
                        Add(accessor, 1, 2, ((Symbol)accessor.First).Name == "get" ? type : null,
                            value: ((Symbol)accessor.First).Name is "set" or "init" ? type : null,
                            inherits: inherits, property: (At(1) as Symbol)?.Name);
                    break;
                default:
                    if (items[0] is KeywordValue key)
                    {
                        if (key.Name == "args") return;
                        members.All.Add(new(member, [], null, [], false, ""));
                        var named = key.Name is "implements" or "extends" && items.Length > 1 ? items[1] : null;
                        foreach (var inner in member.Rest.OfType<List>()) Visit(inner, named);
                    }
                    else if (items.Length >= 2 && BindingList.Items(items[1]) is not null)
                    {
                        // An interface's member has its type before its body.
                        if (word == "definterface") Add(member, 1, 3, At(2));
                        else Add(member, 1, 2, inherits: inherits);
                    }

                    break;
            }
        }
    }
}
