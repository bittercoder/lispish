using System.Runtime.CompilerServices;

namespace Lispish;

// What a macro says of how its call is written, with (declare (shape part... (:example code))) at the start of its body.
// It becomes the same descriptor that a special form has, so errors, completion, signature help, layout and name
// resolution read it as they read a built-in's. It is read from the code alone, so editors need not run the program.
internal static class MacroShape
{
    private const string Written = "A declaration is written (declare (shape part...)).";

    private const string PartWays =
        "A part is a name, a :keyword or 'word written as it is, a vector of parts, or one of (:name x), (:binding x), (:names x), "
        + "(:define x), (:outside x), (:data x), (:type x), (:clause word part...), (:each part...) and (:in-turn name value).";

    private static readonly string[] Directives =
        [":name", ":binding", ":names", ":define", ":outside", ":data", ":type", ":clause", ":each", ":in-turn", ":example"];

    private static readonly Dictionary<string, DefinitionKind> Kinds = new(StringComparer.Ordinal)
    {
        ["value"] = DefinitionKind.Value, ["function"] = DefinitionKind.Function, ["macro"] = DefinitionKind.Macro,
        ["record"] = DefinitionKind.Record, ["class"] = DefinitionKind.Class,
    };

    private static readonly string[] Modifiers = [":when", ":let", ":while"];

    private static readonly ConditionalWeakTable<List, Lazy<Evaluator.SpecialForm>> OfLibraries = [];

    /// <summary>
    /// The shape that a macro's body declares, or null if it declares none. The declaration is taken off the body.
    /// </summary>
    /// <param name="declareIsOwn">Whether the program has something of its own named declare.</param>
    public static Lazy<Evaluator.SpecialForm>? Take(
        Symbol name, List parameters, ref List body, string? doc, bool declareIsOwn, out bool onlyCounts)
    {
        onlyCounts = false;
        if (body.IsEmpty) return null;
        if (!IsDeclaration(body.First, declareIsOwn))
        {
            foreach (var later in body.Rest)
                if (IsDeclaration(later, declareIsOwn))
                    throw Wrong((List)later, later, "Declaration out of place",
                        "declare comes before the rest of the body", "this is after other code",
                        "Put it first in the body, after the doc string.");
            return null;
        }

        var declaration = (List)body.First;
        body = body.Rest;
        if (body.IsEmpty)
            throw Wrong(declaration, declaration, "Missing part", "the macro has no body after its declaration",
                "nothing follows this", "Write the code that the macro makes after the declaration.");
        foreach (var later in body)
            if (IsDeclaration(later, declareIsOwn))
                throw Wrong((List)later, later, "Too many parts", "a macro has one declaration",
                    "this is the second declaration", "Put everything in one (declare (shape ...)).");

        onlyCounts = declaration.Count == 2 && IsShape(declaration[1]) && OnlyCounts(declaration, parameters);
        // Every evaluator reads the library's own declarations, so each of those is read once, when it is first asked
        // for, and its example is left to a test. A program's is read now, so that what is wrong with it is told. It is
        // not kept, as a macro's template may give one list to macros of different names.
        if (declaration.Position.SourceId is { } id && EmbeddedSources.IsEmbedded(id))
            return OfLibraries.GetValue(declaration,
                _ => new Lazy<Evaluator.SpecialForm>(() => Read(name.Name, parameters, declaration, doc, false)));
        return new(Read(name.Name, parameters, declaration, doc, true));
    }

    // (declare (shape ...)), or any (declare ...) where nothing else could be meant by the name.
    private static bool IsDeclaration(SExprBase code, bool declareIsOwn) =>
        IsShapeDeclaration(code)
        || !declareIsOwn && code is List { IsEmpty: false, First: Symbol { Package: null, Name: "declare" } };

    /// <summary>Whether code is written (declare (shape ...)), which tools read as data.</summary>
    public static bool IsShapeDeclaration(SExprBase code) =>
        code is List { Count: 2, First: Symbol { Package: null, Name: "declare" } } list && IsShape(list[1]);

    /// <summary>The same, of code that is being edited.</summary>
    public static bool IsShapeDeclaration(string text, Node code) =>
        code is { Kind: NodeKind.List, Children: [var head, { Kind: NodeKind.List, Children: [var shape, ..] }] }
        && text.AsSpan(head.Start, head.End - head.Start) is "declare"
        && text.AsSpan(shape.Start, shape.End - shape.Start) is "shape";

    private static bool IsShape(SExprBase code) =>
        code is List { IsEmpty: false, First: Symbol { Package: null, Name: "shape" } };

    private static Evaluator.SpecialForm Read(string name, List parameters, List declaration, string? doc, bool checkExample)
    {
        if (declaration.Count < 2)
            throw Wrong(declaration, declaration, "Missing part", "declare needs a shape", "nothing is declared",
                Written);
        if (!IsShape(declaration[1]))
        {
            var word = declaration[1] is List { IsEmpty: false, First: Symbol head } ? head : null;
            var meant = word is null ? [] : Suggest.Similar(word.Name, ["shape"]);
            throw Wrong(declaration, (SExprBase?)word ?? declaration[1], "Unknown declaration",
                $"only a shape can be declared, not {declaration[1].ToSyntax()}", "this is not (shape ...)",
                Suggest.DidYouMean(meant) ?? Written,
                word is null ? [] : FixEdits.Renames(word.Position, word.Name, meant));
        }

        if (declaration.Count > 2)
            throw Wrong(declaration, declaration[2], "Too many parts", "declare takes one (shape ...)",
                "this is after the shape", Written);

        var shape = (List)declaration[1];
        List? example = null;
        var written = new System.Collections.Generic.List<SExprBase>();
        foreach (var item in shape.Rest)
        {
            if (item is not List { IsEmpty: false, First: KeywordValue { Name: "example" } } given)
            {
                written.Add(item);
                continue;
            }

            if (example is not null)
                throw Wrong(declaration, given, "Too many parts", "a shape has one example",
                    "this is the second example", "Keep one (:example ...).");
            if (given.Count != 2 || given[1] is not List { IsEmpty: false })
                throw Wrong(declaration, given, "Wrong part", ":example takes one call of the macro",
                    "this is not one call", $"Write (:example ({name} ...)).");
            example = given;
        }

        var parts = Parts(written, declaration);
        var signature = parts.Count == 0 ? $"({name})" : $"({name} {string.Join(' ', parts.Select(NativeSignature.Render))})";
        var descriptor = new Evaluator.SpecialForm(signature, doc ?? "")
        {
            Parts = parts,
            Example = example is null ? null : example[1].ToSyntax(),
            FromMacro = true,
            DeclaredName = name
        };
        RequireAgreement(name, parameters, parts, declaration, shape);
        if (checkExample && example is not null) CheckExample(name, descriptor, (List)example[1], declaration);
        return descriptor;
    }

    private enum Section { Required, Optional, Rest, Key }

    // The parts written in one list, where &optional, & and &key mean what they do among parameters.
    private static System.Collections.Generic.List<FormPart> Parts(IEnumerable<SExprBase> items, List declaration)
    {
        var parts = new System.Collections.Generic.List<FormPart>();
        var section = Section.Required;
        Symbol? marker = null;
        var before = 0; // how many parts there were at the marker
        foreach (var item in items)
        {
            if (item is Symbol { Package: null, Name: ['&', ..] } next)
            {
                RequireAfterMarker();
                var to = next.Name switch
                {
                    "&optional" when section == Section.Required => Section.Optional,
                    "&" or "&body" when section != Section.Key => Section.Rest,
                    "&key" when section != Section.Key => Section.Key,
                    "&optional" or "&" or "&body" or "&key" => throw Wrong(declaration, next, "Wrong part",
                        $"{next.Name} cannot be written here", "this is out of order",
                        "The order is: parts, &optional parts, & part, &key parts."),
                    _ => throw UnknownMarker(declaration, next)
                };
                (section, marker, before) = (to, next, parts.Count);
                continue;
            }

            var clause = item is List { IsEmpty: false, First: KeywordValue { Name: "clause" } };
            var part = section == Section.Key && !clause ? Option(item, declaration) : Part(item, declaration);
            // A clause is found by the word it starts with, so it may be written after what repeats.
            if (part.Placement == PartPlacement.Positional && section == Section.Rest
                && (parts.Count > before || parts.Any(p => p is { Placement: PartPlacement.Positional, Repeats: true })))
                throw Wrong(declaration, item, "Too many parts", "one part follows &, and it repeats",
                    "this is a second part after &",
                    "For a vector written over and over, give one part after &, such as [name value].");
            if (part.Placement != PartPlacement.Option)
                part = part with { Optional = section != Section.Required, Repeats = section == Section.Rest };
            if (part.Name == "body") part = part with { IsBody = true };
            if (parts.Any(p => p.Name == part.Name))
                throw Wrong(declaration, item, "Name used twice", $"two parts are named {part.Name}",
                    $"{part.Name} is already a part", "Give each part of a vector its own name.");
            parts.Add(part);
        }

        RequireAfterMarker();
        return parts;

        void RequireAfterMarker()
        {
            if (marker is not null && parts.Count == before)
                throw Wrong(declaration, marker, "Missing part", $"{marker.Name} has no part after it",
                    "nothing follows this", $"Write the part after {marker.Name}, as in {marker.Name} body.");
        }
    }

    private static EvalException UnknownMarker(List declaration, Symbol marker)
    {
        string[] meant = marker.Name == "&rest" ? ["&"] : [.. Suggest.Similar(marker.Name, ["&optional", "&key"])];
        return Wrong(declaration, marker, "Unknown marker", $"a shape has no {marker.Name}", "this is not a marker",
            Suggest.DidYouMean(meant) ?? "The markers are &optional, & and &key.",
            FixEdits.Renames(marker.Position, marker.Name, meant));
    }

    // What follows &key is an option: the keyword of its name, and then what is written after that.
    private static FormPart Option(SExprBase item, List declaration)
    {
        var part = item switch
        {
            Symbol { Package: null } => Part(item, declaration),
            List { IsEmpty: false, First: KeywordValue { Name: "name" or "binding" or "names" or "define" or "outside" or "data" or "type" } } =>
                Part(item, declaration),
            _ => throw Wrong(declaration, item, "Wrong part", $"expected the name of an option, got {item.ToSyntax()}",
                "this does not name an option",
                "Write a name after &key, as in &key step for :step, or a kind such as (:name as).")
        };
        return part with { Name = ":" + part.Name, Shown = part.Name, Placement = PartPlacement.Option, Optional = true };
    }

    private static FormPart Part(SExprBase item, List declaration) => item switch
    {
        Symbol { Package: null } name => new FormPart(name.Name),
        KeywordValue keyword => Literal(":" + keyword.Name),
        List { Count: 2, First: Symbol { Name: "quote" } } quoted when quoted[1] is Symbol { Package: null } word =>
            Literal(word.Name),
        List { IsEmpty: false, First: KeywordValue directive } list => Directive(directive, list, declaration),
        List { IsEmpty: false, First: not Symbol { Name: "quote" } } list => Group(list, list, declaration),
        VectorValue { Count: > 0 } vector => Group(vector.Items, BindingList.Items(vector)!, declaration, bracketed: true),
        _ => throw Wrong(declaration, item, "Wrong part", $"{item.ToSyntax()} is not a part of a shape",
            "this is not a part", PartWays)
    };

    private static FormPart Literal(string word) => new(word) { Role = PartRole.Data, Special = PartSpecial.Literal };

    private static FormPart Group(IEnumerable<SExprBase> items, List at, List declaration, bool bracketed = false)
    {
        var inside = Parts(items, declaration);
        var group = FormPart.Group("list", [.. inside]) with { ShapedAsVector = bracketed };
        return Named(group);
    }

    private static FormPart Directive(KeywordValue directive, List list, List declaration)
    {
        var written = ":" + directive.Name;
        switch (directive.Name)
        {
            case "clause":
                if (list.Count < 2 || list[1] is not Symbol { Package: null } word)
                    throw Wrong(declaration, list.Count < 2 ? list : list[1], "Missing part",
                        ":clause needs the word that the clause starts with", "this has no word",
                        "Write (:clause word part...), as in (:clause else & body).");
                return FormPart.Clause(word.Name, [.. Parts(list.Skip(2), declaration)]);

            case "in-turn":
                return InTurn(list, declaration);

            case "each":
                var each = Parts(list.Rest, declaration);
                if (each.Count == 0 || !each.All(p => p is { Positional: true, Optional: false, Repeats: false }))
                    throw Wrong(declaration, list, "Wrong part",
                        ":each takes parts that are written every time round", "this cannot be written over and over",
                        "Write (:each name value), with no &optional, &, &key or clause.");
                var tuples = FormPart.Tuples("list", [.. each]);
                return Named(tuples);

            case "name" or "binding" or "names" or "define" or "outside" or "data" or "type":
                var most = directive.Name == "define" ? 3 : 2;
                if (list.Count < 2 || list.Count > most || list[1] is not Symbol { Package: null, Name: not ['&', ..] } name)
                    throw Wrong(declaration, list, "Wrong part", $"{written} takes the name of the part",
                        "this does not name one part", $"Write ({written} name).");
                var part = new FormPart(name.Name);
                if (directive.Name != "define") return Kind(part, directive.Name);
                var kind = DefinitionKind.Value;
                if (list.Count == 3
                    && !(list[2] is KeywordValue said && Kinds.TryGetValue(said.Name, out kind)))
                    throw Wrong(declaration, list[2], "Unknown kind", $"{list[2].ToSyntax()} is not a kind of definition",
                        "this is not a kind",
                        "The kinds are :value, :function, :macro, :record and :class.");
                return part with { Role = PartRole.Binds, Defined = kind };

            default:
                var meant = Suggest.Similar(written, Directives);
                throw Wrong(declaration, list.First, "Unknown kind of part", $"a shape has no {written}",
                    "this is not a kind of part", Suggest.DidYouMean(meant) ?? PartWays,
                    FixEdits.Renames(list.First.Position, written, meant));
        }
    }

    // (:in-turn name value modifier...) is a vector of names and values, as in let, where the listed modifiers may also
    // be written.
    private static FormPart InTurn(List list, List declaration)
    {
        var items = list.ToArray();
        if (items.Length < 3 || items[1] is not Symbol { Package: null, Name: not ['&', ..] } name
            || items[2] is not Symbol { Package: null, Name: not ['&', ..] } value || name.Name == value.Name)
            throw Wrong(declaration, list, "Wrong part",
                ":in-turn takes two names, one for the names and one for the values", "this does not give two different names",
                "Write (:in-turn name value), with any of :when, :let and :while after them.");

        var pair = Pair(name.Name, value.Name);
        var modifiers = new System.Collections.Generic.List<FormPart>();
        foreach (var item in items.Skip(3))
        {
            var written = item is KeywordValue keyword ? ":" + keyword.Name : null;
            if (written is null || !Modifiers.Contains(written))
            {
                var meant = written is null ? [] : Suggest.Similar(written, Modifiers);
                throw Wrong(declaration, item, "Unknown modifier", $"{item.ToSyntax()} is not a modifier",
                    "this is not a modifier",
                    Suggest.DidYouMean(meant) ?? "The modifiers are :when, :let and :while.",
                    FixEdits.Renames(item.Position, written ?? "", meant));
            }

            if (modifiers.Any(m => m.Name == written))
                throw Wrong(declaration, item, "Name used twice", $"{written} is listed twice",
                    $"{written} is already listed", $"Write {written} once. A call may give it any number of times.");
            modifiers.Add(written == ":let"
                ? Named(Bindings(Pair("name", "value"))) with { Name = written, Placement = PartPlacement.Option, Optional = true }
                : FormPart.Option(written, PartRole.Code) with { Shown = "test" });
        }

        var group = Bindings([.. pair, .. modifiers]);
        return Named(modifiers.Count == 0 ? group : group with { Special = PartSpecial.Modified });

        static FormPart Bindings(params FormPart[] parts) => FormPart.Tuples("list", parts) with { PassesOnBinds = true };

        static FormPart[] Pair(string name, string value) =>
        [
            new FormPart(name) { Role = PartRole.Binds, Special = PartSpecial.Pattern, BoundAfterNext = true, HiddenFromOwnValue = true },
            new FormPart(value)
        ];
    }

    private static FormPart Kind(FormPart part, string kind) => kind switch
    {
        "name" => part with { Role = PartRole.Binds },
        "binding" => part with { Role = PartRole.Binds, Special = PartSpecial.Pattern },
        "names" => part with { Role = PartRole.Binds, Special = PartSpecial.NameList },
        "outside" => part with { Role = PartRole.Value },
        "data" => part with { Role = PartRole.Data, Special = PartSpecial.Quoted },
        _ => part with { Role = PartRole.Data, Special = PartSpecial.TypeName }
    };

    // A list in a macro's shape is called by how it is written.
    private static FormPart Named(FormPart group)
    {
        var written = NativeSignature.Render(group);
        return group with { Name = written, Shown = written };
    }

    /// <summary>
    /// Whether a shape refuses no call that the macro's parameters take, as where it is written as they are, name for
    /// name. It is told from the code, so that the shape need not be read to know it.
    /// </summary>
    public static bool OnlyCounts(List declaration, List parameters)
    {
        var written = parameters;
        foreach (var item in ((List)declaration[1]).Rest)
        {
            if (item is List { IsEmpty: false, First: KeywordValue { Name: "example" } }) continue;
            if (written.IsEmpty || item is not Symbol part || written.First is not Symbol parameter
                || Evaluator.IsRestMarker(part) != Evaluator.IsRestMarker(parameter)
                || !Evaluator.IsRestMarker(part) && part.Name.StartsWith('&'))
                return false;
            written = written.Rest;
        }

        return written.IsEmpty;
    }

    // A shape says which calls are right, so the parameters have to take every one of them, and so does a pattern that
    // stands where the shape has a list.
    private static void RequireAgreement(
        string name, List parameters, IReadOnlyList<FormPart> parts, List declaration, List written,
        FormPart? group = null)
    {
        var (required, variadic) = Evaluator.PatternArity(parameters);
        // A clause that has to be written is one of the arguments, as a part with a place of its own is.
        var fewest = parts.Count(p => !p.Optional);
        var most = parts.Any(p => p.Repeats || !p.Positional) ? int.MaxValue : parts.Count;
        if (fewest < required || most > (variadic ? int.MaxValue : required))
        {
            var takes = (variadic ? "at least " : "") + Suggest.Plural(required, "argument");
            var allows = fewest < required
                ? Suggest.Plural(fewest, "argument")
                : most == int.MaxValue ? "any number of arguments" : Suggest.Plural(most, "argument");
            throw Wrong(declaration, written, "Shape does not fit",
                $"the shape lets {group?.Name ?? "a call"} have {allows}, but {parameters.ToSyntax()} takes {takes}",
                $"{(group is null ? "this" : group.Name)} allows {allows}, but {(group is null ? name : parameters.ToSyntax())} takes {takes}",
                group is null
                    ? "Make the shape and the parameters take the same number of arguments."
                    : "Make the vector in the shape and the pattern in the parameters take the same number of items.");
        }

        var parameter = parameters;
        for (var i = 0; i < required && parts[i] is { Positional: true, Repeats: false } part; i++, parameter = parameter.Rest)
            if (part is { Parts: { } inside, StartsAgain: false } && parameter.First is List pattern)
                RequireAgreement(name, pattern, inside, declaration, written, part);
    }

    private static void CheckExample(string name, Evaluator.SpecialForm shape, List example, List declaration)
    {
        if (example.First is not Symbol head || head.Name != name)
            throw Wrong(declaration, example.First, "Wrong part", $"the example is not a call of {name}",
                $"this is not {name}", $"Write (:example ({name} ...)).");
        string reason;
        try
        {
            Check(shape with { Example = null }, example, new Environment());
            return;
        }
        catch (EvalException error)
        {
            reason = error.Detail.StartsWith(name + ": ", StringComparison.Ordinal)
                ? error.Detail[(name.Length + 2)..]
                : error.Detail;
        }

        throw Wrong(declaration, example, "Example does not fit", $"the example does not fit the shape: {reason}",
            reason, $"Change the example or the shape, which is written {shape.Signature}.");
    }

    /// <summary>The shape with the macro called by a name, which may be written through an alias.</summary>
    public static Evaluator.SpecialForm Named(Evaluator.SpecialForm shape, string name)
    {
        var declared = shape.DeclaredName!;
        if (declared == name) return shape;
        var own = $"({declared}";
        return shape with
        {
            DeclaredName = name,
            Signature = $"({name}{shape.Signature[own.Length..]}",
            Example = shape.Example is { } example && example.StartsWith(own, StringComparison.Ordinal)
                ? $"({name}{example[own.Length..]}"
                : shape.Example
        };
    }

    /// <summary>Raises the error for a call that is not written as its macro's shape says.</summary>
    public static void Check(Evaluator.SpecialForm shape, List call, Environment env)
    {
        // Named as it is written here, which may be through an alias.
        var name = call.First is Symbol head ? head.Name : shape.DeclaredName!;
        var matcher = new NativeShape(name, () =>
        {
            var named = Named(shape, name);
            return (named.Signature, named.Example);
        }, shape.Parts!);
        var writing = matcher.Match(call, env);
        foreach (var (word, meant) in writing.Suspects)
            if (!env.TryLookup(word, out _))
                throw matcher.UnknownClause(word, meant);
    }

    private static EvalException Wrong(
        List declaration, SExprBase at, string title, string message, string label, string hint,
        IReadOnlyList<Fix>? fixes = null)
    {
        var position = at.Position.IsKnown ? at.Position : declaration.Position;
        return new EvalException($"declare: {message}", position)
        {
            Explain = _ => new Diagnostic(title)
            {
                Primary = new Label(default, label),
                Hint = hint,
                Fixes = fixes ?? []
            }
        };
    }
}
