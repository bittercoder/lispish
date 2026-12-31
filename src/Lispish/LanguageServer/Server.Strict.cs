namespace Lispish.LanguageServer;

// What strict mode asks of a file: that results are declared or can be worked out, that nothing of unknown type is given
// to a typed parameter, and that a match covers every case. Nothing here is said of a file that is not strict.
internal sealed partial class Server
{
    private bool _allStrict;

    /// <summary>Has every text that is checked held to strict mode, whatever it says.</summary>
    public Server AsStrict()
    {
        _allStrict = true;
        return this;
    }

    private readonly Dictionary<string, (DateTime Written, bool Strict)> _strictProjects = [];

    private bool IsStrict(FileInfo file, SourceLists lists)
    {
        if (_allStrict) return true;
        try
        {
            if (lists.Forms.Any(f => f is List { Count: 1, First: Symbol { Name: "strict" } })) return true;
        }
        catch (ParseException)
        {
            return false;
        }

        if (!Uri.TryCreate(file.Uri, UriKind.Absolute, out var uri) || !uri.IsFile
            || Path.GetDirectoryName(uri.LocalPath) is not { } folder || Project.FindAbove(folder) is not { } project)
            return false;
        try
        {
            var written = File.GetLastWriteTimeUtc(project);
            if (!_strictProjects.TryGetValue(project, out var known) || known.Written != written)
                _strictProjects[project] = known = (written, Project.Read(project, needsMain: false).Strict);
            return known.Strict;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            // The project file says for itself what is wrong with it, and is not read again until it changes.
            _strictProjects[project] = (File.GetLastWriteTimeUtc(project), false);
            return false;
        }
    }

    // What the rules are told of the file by the check of its types.
    private sealed record StrictFile(
        FileInfo File, string Text, TextIndex Index, SourceLists Lists, SymbolResolver Resolver, Inference Inference,
        ITypeSource Types, Func<SExprBase, DeclaredParameter?> KnownAs, Func<Symbol, int?> DeclarationOf,
        Func<IReadOnlyDictionary<string, TypeExpr>> Named,
        IReadOnlyList<(List Form, bool IsStep)> Forms);

    private void StrictRules(StrictFile strict, List<Finding> findings, HashSet<(TextRange, string, string)> seen)
    {
        var (file, text, index, lists, resolver, inference, types, knownAs, declarationOf, named_, forms) = strict;

        void Add(Diagnostic diagnostic, SourcePosition at, int severity)
        {
            if (SeverityOf("strict", severity) is not (> 0 and var shown)) return;
            // What is only offered stays a hint.
            var found = Diagnostics.From(text, diagnostic, at, diagnostic.Text ?? diagnostic.Title,
                severity == Hint ? Hint : shown, "strict");
            if (seen.Add((found.Range, found.Message, "strict"))) findings.Add(found);
        }

        SourcePosition PositionAt(int offset)
        {
            var (line, character) = index.PositionOf(offset);
            return new SourcePosition(line + 1, character + 1);
        }

        string Written(SExprBase code)
        {
            var start = index.Offset(code.Position);
            return Parser.EndOfExpression(text, start) is { } end ? text[start..end] : code.ToSyntax();
        }

        // The parameters that are written as a name alone, by where each is declared.
        var bare = new Dictionary<int, Symbol>();
        foreach (var (form, _) in forms)
        {
            if (form.First is not Symbol head) continue;
            var word = Evaluator.Unprefixed(head.Name);
            if (word == "dotimes" && form.Count > 1 && BindingList.Items(form[1]) is [Symbol counter, ..]
                && declarationOf(counter) is { } counted)
                inference.Bind(counted, () => new(new NamedType("Integer")));
            var written = DefinitionHeads.IsLambda(word) && form.Count > 1 ? BindingList.Items(form[1])
                : DefinitionHeads.IsDefn(word) && form.Count > DefnLayout.ParametersAt(form)
                    ? BindingList.Items(form[DefnLayout.ParametersAt(form)])
                    : null;
            foreach (var parameter in written ?? List.Empty)
            {
                if (parameter is Symbol { Name: ['&', ..] }) break;
                if (parameter is Symbol name && declarationOf(name) is { } at) bare[at] = name;
            }
        }

        Dictionary<string, List<(string Name, string Pattern)>>? unions = null;
        foreach (var (form, isStep) in forms)
        {
            // A step is written without what it is threaded, so it is read with the form that threads it.
            if (isStep || form.First is not Symbol head || !form.Position.IsKnown) continue;
            var word = Evaluator.Unprefixed(head.Name);
            // A declaration of metadata is written like a function and is none.
            if (word == "defmeta") continue;
            if (DefinitionHeads.IsDefn(word) || DefinitionHeads.IsDefine(word)) Result(word, form);
            else if (head.Name is "->" or "->>" && types.IsLanguage(head)) Threaded(form, head.Name == "->>");
            else if (head.Name == "match" && form.Count > 3 && types.IsLanguage(head)) Match(form);
            else Arguments(head, form);
        }

        void Result(string word, List form)
        {
            form = MetaClause.TakeDef(form).Left;
            var (name, parameters, body) = word switch
            {
                _ when DefinitionHeads.IsDefn(word) && form.Count > DefnLayout.ParametersAt(form) + 1 =>
                    (form[1] as Symbol, form[DefnLayout.ParametersAt(form)], form.Last()),
                _ when DefinitionHeads.IsDefine(word) && form.Count > 2 && form[1] is List { IsEmpty: false } signature
                    && !TypeSyntax.IsAnnotated(signature) =>
                    (signature.First as Symbol, signature, form.Last()),
                _ when DefinitionHeads.IsDefine(word) && form.Count == 3 && form[2] is List { Count: > 2, First: Symbol lambda } made
                    && DefinitionHeads.IsLambda(Evaluator.Unprefixed(lambda.Name)) => (form[1] as Symbol, made[1], made.Last()),
                _ => (null, null, null)
            };
            if (name is null || !name.Position.IsKnown || !parameters!.Position.IsKnown || ResultIn(word, form) is not null)
                return;

            var worked = GenericName.Split(name.Name).Variables.Count > 0 ? null : inference.TypeOf(body!);
            var said = Label(name);
            if (worked is null || worked.Type.Equals(TypeExpr.Any))
            {
                Add(new Diagnostic("Result of unknown type")
                {
                    Primary = new Label(name.Position, $"what {said} returns is unknown"),
                    Text = $"{said}: strict mode needs to know what it returns",
                    Hint = "Write :returns and a type after its parameters."
                }, name.Position, Error);
                return;
            }

            // A function that only throws has no result to write.
            if (worked.Type is NamedType { Name: "Nothing" } || !Reads(worked.Type)) return;
            var end = Parser.EndOfExpression(text, index.Offset(parameters.Position));
            if (end is not { } after) return;
            Add(new Diagnostic("Result not written")
            {
                Primary = new Label(name.Position, $"{said} returns {worked.Type}, as worked out"),
                Hint = "Write it, so that it is checked and stays so.",
                Fixes = [new Fix($"Write :returns {worked.Type}", [new Edit(PositionAt(after), 0, $" :returns {worked.Type}")],
                    Confidence.Certain)]
            }, name.Position, Hint);
        }

        static string Label(Symbol name) => GenericName.Split(name.Name).Name;

        // Whether a type that was worked out can be written back.
        bool Reads(TypeExpr type)
        {
            try
            {
                return Parser.ParseAll(type.ToString()) is [var written] && types.ReadType(written, []) is not null;
            }
            catch (ParseException)
            {
                return false;
            }
        }

        // Each step is judged as the call that it makes, with what the steps before it give in its place.
        void Threaded(List form, bool last)
        {
            foreach (var (head, call, before) in Steps(form, last))
                if (head is Symbol function) Arguments(function, call, before);
        }

        // What is threaded from a step before is in no place of its own in the text.
        void Arguments(Symbol head, List call, SExprBase? threaded = null)
        {
            switch (types.CalleeOf(head))
            {
                case Callable.Program { Closure: { Types: { } declared } closure }:
                    foreach (var (at, argument) in Evaluator.Placed(closure, call))
                        if (declared.Each[at] is { } wanted)
                            Unknown(head, closure.Parameters[at], wanted.Type, argument, threaded);
                    break;
                case Callable.Library { Signature: var signature }:
                    foreach (var (name, wanted, argument) in Evaluator.Placed(signature, call))
                        Unknown(head, name, wanted, argument, threaded);
                    break;
                case Callable.Constructor { Record: var record }:
                    var values = call.Rest.ToArray();
                    for (var i = 0; i < values.Length && i < record.Fields.Count; i++)
                        Unknown(head, record.Fields[i].Name, record.Fields[i].Type, values[i], threaded);
                    break;
            }
        }

        // Whether a parameter of a type asks anything of what it is given.
        static bool Asks(TypeExpr type) => !type.Equals(TypeExpr.Any) && !Unify.HasVariables(type) && type switch
        {
            FunctionType => false,
            NamedType { Name: "Function" or "Object" } => false,
            UnionType union => union.Choices.All(Asks) || union.Choices.All(c => c.Equals(TypeExpr.Nil) || Asks(c)),
            _ => true
        };

        void Unknown(Symbol function, string parameter, TypeExpr wanted, SExprBase argument, SExprBase? threaded)
        {
            if (wanted is DeclaredType { Protocol: { } protocol }) Satisfies(function, parameter, protocol, argument);
            if (!Asks(wanted) || argument is not (Symbol or List { IsEmpty: false }) || !argument.Position.IsKnown) return;
            var composed = ReferenceEquals(argument, threaded);
            if (knownAs(argument) is { } known && !known.Type.Equals(TypeExpr.Any)) return;
            int? declaration = null;
            if (argument is Symbol symbol)
            {
                // Only what the file binds: a name of another file or of the library says nothing here.
                declaration = declarationOf(symbol);
                if (declaration is null || file.Definitions.Any(d => d.Name == symbol.Name && d.Form != "def")) return;
            }
            else if (((List)argument).First is Symbol made && IsUnasked(made))
            {
                return;
            }

            var said = composed ? "what is threaded in" : Blame.ShownWithin(argument, 60);
            var shownAt = composed ? function.Position : argument.Position;
            var written = composed ? "" : Written(argument);
            var fixes = new System.Collections.Generic.List<Fix>();
            // What is composed by threading has no text to edit.
            if (!composed && Reads(wanted))
                fixes.Add(declaration is { } at && bare.TryGetValue(at, out var named)
                    ? new Fix($"Declare {named.Name} as {wanted}",
                        [new Edit(named.Position, named.Name.Length, $"({named.Name} :type {wanted})")], Confidence.Likely)
                    : new Fix($"Check it with (expect {wanted} ...)",
                        [new Edit(argument.Position, written.Length, $"(expect {wanted} {written})")], Confidence.Likely));
            Add(new Diagnostic("Unknown value")
            {
                Primary = new Label(shownAt, $"the type of {said} is unknown until it runs"),
                Text = $"{function.Name}: {parameter} takes {Inference.Article(Unify.Show(wanted))}, and the type of {said} is unknown until it runs",
                Hint = declaration is { } own && bare.ContainsKey(own)
                    ? $"Declare what {said} takes, or check it with expect or matches? before the call."
                    : "Check it with expect, or ask with matches? before the call.",
                Fixes = fixes
            }, shownAt, Error);
        }

        // A value of a known type that the file gives no methods to. Others may give it them later.
        void Satisfies(Symbol function, string parameter, string protocol, SExprBase argument)
        {
            var known = knownAs(argument)?.Type ?? inference.TypeOf(argument)?.Type;
            string[] types = known switch
            {
                NamedType { Name: var name } => ExtendedAs(name),
                RecordStaticType record => [record.Name],
                _ => []
            };
            var at = argument.Position.IsKnown ? argument.Position : function.Position;
            if (types is not [var type, ..] || !at.IsKnown
                || Extended(file, lists, protocol) is not { } extended || types.Any(extended.Contains)) return;
            Add(new Diagnostic("Does not satisfy a protocol")
            {
                Primary = new Label(at, $"nothing here gives {type} the methods of {protocol}"),
                Text = $"{function.Name}: {parameter} takes a value that satisfies {protocol}, and {type} does not",
                Hint = $"Give it them with (extend {type} {protocol} ...)."
            }, at, Error);
        }

        // The names that extend writes for the kinds of value that a type has.
        static string[] ExtendedAs(string name) => name switch
        {
            "Integer" => ["int", "bigint", "byte"],
            "Int32" or "Int64" => ["int"],
            "String" => ["string"],
            "Double" => ["double"],
            "Decimal" => ["decimal"],
            "Boolean" => ["boolean"],
            "Char" => ["char"],
            "Keyword" => ["keyword"],
            _ => []
        };

        // What makes a function or a value as written, and .NET, whose types are not read here.
        bool IsUnasked(Symbol head) =>
            Evaluator.Unprefixed(head.Name) is var word && (DefinitionHeads.IsLambda(word)
                || word is "quote" or "quasiquote" or "new" or "expect")
            || head.Name.AsSpan().IndexOfAny('.', ':') >= 0 && _crossFile.OriginOf(file, head.Name) is null
               && types.CalleeOf(head) is null;

        void Match(List form)
        {
            var clauses = Inference.MatchClauses(form);
            var covered = new HashSet<SExprBase>();
            var unclear = new HashSet<string>(StringComparer.Ordinal);
            foreach (var clause in clauses.Where(c => c.Guard is null))
            foreach (var pattern in Alternatives(clause.Pattern))
            {
                if (pattern is KeywordValue { Name: "else" } or Symbol) return;
                if (pattern is List { IsEmpty: false, First: Symbol } record)
                {
                    var word = CaseName(pattern)!;
                    if (record.Rest.All(part => part is Symbol)) covered.Add(new Symbol(word));
                    // Patterns of true and false, or of cases within cases, may cover one between them, which is not
                    // worked out here. Other constants never do.
                    else if (record.Rest.Any(part => part is BooleanValue or NilValue or List)) unclear.Add(word);
                }
                else covered.Add(pattern);
            }

            var missing = new System.Collections.Generic.List<(string Name, string Pattern)>();
            var named = clauses.SelectMany(c => Alternatives(c.Pattern)).Select(CaseName).OfType<string>().ToList();
            // Read only for a match that names a case, and once for the file.
            if (named.Count > 0) unions ??= Unions();
            var head = named.FirstOrDefault(n => unions!.ContainsKey(n));
            if (head is not null)
            {
                missing.AddRange(unions![head]
                    .Where(c => !covered.Contains(new Symbol(c.Name)) && !unclear.Contains(c.Name)));
            }
            else
            {
                if (knownAs(form[1]) is not { Type: var subject }) return;
                var nil = subject is UnionType union && union.Choices.Contains(TypeExpr.Nil);
                if (Evaluator.ChoicesOf(subject) is not { } values) return;
                // Keywords name members of an enum however they are spelled.
                var isEnum = Evaluator.TakesEnum(subject);
                bool Covers(SExprBase value) => covered.Contains(value) || isEnum && covered.Any(c => DotNet.SameMember(c, value));
                missing.AddRange(values.Select(v => v.Value).Where(v => !Covers(v))
                    .Select(v => (v.ToSyntax(), v.ToSyntax())));
                if (nil && !covered.Contains(NilValue.Instance)) missing.Add(("nil", "nil"));
            }

            if (missing.Count == 0) return;
            var names = string.Join(", ", missing.Select(m => m.Name));
            var start = index.Offset(form.Position);
            var fixes = Parser.EndOfExpression(text, start) is { } end
                ? [new Fix("Add the missing cases",
                    [new Edit(PositionAt(end - 1), 0, string.Concat(missing.Select(m => $" {m.Pattern} nil")))],
                    Confidence.Suggestion)]
                : Array.Empty<Fix>();
            var keyword = (Symbol)form.First;
            Add(new Diagnostic("Match does not cover every case")
            {
                Primary = new Label(keyword.Position, $"nothing here fits {names}"),
                Text = $"match: not exhaustive, missing {names}",
                Hint = $"Add a clause for {string.Join(" and ", missing.Select(m => m.Pattern))}, or :else with a result for the rest.",
                Fixes = fixes
            }, keyword.Position, Error);
        }

        // The case that a pattern takes apart, by its own name, however it is qualified.
        static string? CaseName(SExprBase pattern) => pattern is List { IsEmpty: false, First: Symbol name }
            ? name.Name[(name.Name.LastIndexOf('/') + 1)..]
            : null;

        static IEnumerable<SExprBase> Alternatives(SExprBase pattern) =>
            pattern is List { IsEmpty: false, First: Symbol { Name: "or" } } any ? any.Rest.SelectMany(Alternatives) : [pattern];

        // The cases of the unions of records that the file can name, by the name of each case.
        Dictionary<string, List<(string Name, string Pattern)>> Unions()
        {
            var unions = new Dictionary<string, List<(string Name, string Pattern)>>(StringComparer.Ordinal);
            // A union is reached by its own name and by each of its cases'.
            foreach (var sum in Declarations(named_()).Select(d => d.Use.Definition).Where(d => d.Kind == TypeDefKind.Sum)
                         .Distinct((IEqualityComparer<TypeDef>)ReferenceEqualityComparer.Instance))
            {
                var cases = sum.Cases
                    .Select(c => (c.Name, $"({string.Join(' ', c.Fields.Select(f => f.Name).Prepend(c.Name))})"))
                    .ToList();
                foreach (var one in cases) unions.TryAdd(one.Name, cases);
            }

            return unions;
        }
    }
}
