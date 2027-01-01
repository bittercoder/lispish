namespace Lispish.LanguageServer;

// What strict mode asks of a file: that results are declared or can be worked out, and that nothing of unknown type is given
// to a typed parameter. Nothing here is said of a file that is not strict.
internal sealed partial class Server
{
    private bool _allStrict;

    /// <summary>Has every text that is checked held to strict mode, whatever it says.</summary>
    public Server AsStrict()
    {
        _allStrict = true;
        return this;
    }

    private readonly Dictionary<string, (DateTime Written, bool? Strict)> _strictProjects = [];

    // The file's own (language ...) comes before its project's (:language ...), which comes before the default.
    private bool IsStrict(FileInfo file, string text, SourceLists lists)
    {
        if (_allStrict) return true;
        bool? own;
        try
        {
            own = LanguageClause.StrictIn(lists.Forms, text);
        }
        catch (ParseException)
        {
            own = null;
        }

        return own ?? ProjectStrict(file) ?? LanguageClause.DefaultTypes == "strict";
    }

    private bool? ProjectStrict(FileInfo file)
    {
        if (!Uri.TryCreate(file.Uri, UriKind.Absolute, out var uri) || !uri.IsFile
            || Path.GetDirectoryName(uri.LocalPath) is not { } folder || Project.FindAbove(folder) is not { } project)
            return null;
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
            _strictProjects[project] = (File.GetLastWriteTimeUtc(project), null);
            return null;
        }
    }

    // What the rules are told of the file by the check of its types.
    private sealed record StrictFile(
        FileInfo File, string Text, TextIndex Index, SourceLists Lists, SymbolResolver Resolver, Inference Inference,
        ITypeSource Types, Func<SExprBase, DeclaredParameter?> KnownAs, Func<Symbol, int?> DeclarationOf,
        IReadOnlyList<(List Form, bool IsStep)> Forms);

    private void StrictRules(StrictFile strict, List<Finding> findings, HashSet<(TextRange, string, string)> seen)
    {
        var (file, text, index, lists, resolver, inference, types, knownAs, declarationOf, forms) = strict;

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

        foreach (var (form, isStep) in forms)
        {
            // A step is written without what it is threaded, so it is read with the form that threads it.
            if (isStep || form.First is not Symbol head || !form.Position.IsKnown) continue;
            var word = Evaluator.Unprefixed(head.Name);
            // A declaration of metadata is written like a function and is none.
            if (word == "defmeta") continue;
            if (DefinitionHeads.IsDefn(word) || DefinitionHeads.IsDefine(word)) Result(word, form);
            else if (head.Name is "->" or "->>" && types.IsLanguage(head)) Threaded(form, head.Name == "->>");
            else if (head.Name == "match" && types.IsLanguage(head)) continue;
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
            var held = knownAs(argument)?.Type;
            if (held is not null && !held.Equals(TypeExpr.Any)) return;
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
            if (held is not null && SomeCaseOf(held, wanted) is var (union, one))
            {
                var may = $"{said} is {Inference.Article(union)}, which may not be {Inference.Article(one)}";
                Add(new Diagnostic("Value that may not fit")
                {
                    Primary = new Label(shownAt, may),
                    Text = $"{function.Name}: {parameter} takes {Inference.Article(Unify.Show(wanted))}, and {may}",
                    Hint = $"Take it apart with match, or check it with {one}? or expect before the call.",
                    Fixes = fixes
                }, shownAt, Error);
                return;
            }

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

        // A union and the case of it that is wanted, where that is what is known of a value and asked of it. A union with
        // no type parameters has no type to judge by, only its declaration.
        static (string Union, string Case)? SomeCaseOf(TypeExpr held, TypeExpr wanted) =>
            held.Declared is { Definition: { Kind: TypeDefKind.Sum } sum, CaseName: null }
            && wanted.Declared is { CaseName: { } one } use && SumTypes.SameDefinition(sum, use.Definition)
                ? (sum.Name, one)
                : null;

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
    }
}
