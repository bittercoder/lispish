namespace Lispish.LanguageServer;

// The values that declared types refuse, as far as that can be told from the text: a literal, a name of a declared type,
// and a name of no type. Where which function is called is not certain, nothing is said.
internal sealed partial class Server
{
    /// <summary>The scope of a session whose definitions the text may use, as (check ...) at a REPL asks of.</summary>
    private Environment? Session { get; init; }

    private void WrongTypes(FileInfo file, string text, SourceLists lists, Syntax syntax,
        Dictionary<int, SymbolResolver.Use> byStart, SymbolResolver resolver, Spans opaque, ProgramNames names,
        List<Finding> findings, HashSet<(TextRange, string, string)> seen)
    {
        var index = new TextIndex(text);
        var enums = new HashSet<TypeExpr>(ReferenceEqualityComparer.Instance);
        var programs = new Dictionary<string, Dictionary<string, TypeExpr>>();
        var declaredAt = new Dictionary<int, DeclaredParameter>();
        var reassigned = new HashSet<string>(resolver.Calls
            .Where(c => c.Form is { Count: > 1, First: Symbol { Name: "set!" } } && c.Form[1] is Symbol)
            .Select(c => ((Symbol)c.Form[1]).Name));

        var records = RecordsOf(file, lists);
        var libraries = new Dictionary<string, CallSignature?>(StringComparer.Ordinal);
        HashSet<string>? members = null;

        var callees = new Dictionary<string, (ClosureValue Closure, bool Macro)?>(StringComparer.Ordinal);

        void Emit(Diagnostic diagnostic, SourcePosition position, string detail, string code)
        {
            if (SeverityOf(code, Error) is not (> 0 and var severity)) return;
            var found = Diagnostics.From(text, diagnostic, position, detail, severity, code);
            if (seen.Add((found.Range, found.Message, code))) findings.Add(found);
        }

        void Report(EvalException error) => Emit(error.Diagnostic, error.Position, error.Detail, "wrong-type");

        void Spelled(Symbol written, string spelled)
        {
            var start = index.Offset(written.Position);
            var range = new TextRange(start, start + written.Name.Length);
            var message = $"write {spelled} for {written.Name}, which is C#'s name for it";
            if (SeverityOf("type-spelling", Warning) is not (> 0 and var severity) || !seen.Add((range, message, "type-spelling"))) return;
            findings.Add(new Finding(range, severity, "type-spelling", message)
            {
                Fixes = [new DocumentFix($"Write {spelled}", Confidence.Certain, [(range.Start, range.End, spelled)])]
            });
        }

        // Each definition of the document, for the names of its types and its defaults.
        foreach (var (written, _, _, _) in resolver.Calls)
        {
            if (!written.Position.IsKnown) continue;
            var start = index.Offset(written.Position);
            var range = new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1);
            if (opaque.Holds(range) || lists.At(start) is not { } form) continue;
            form = MetaClause.TakeDef(form).Left;

            if (form is { Count: 3, First: Symbol { Name: "def" } } && form[1] is List annotated
                && TypeSyntax.IsAnnotated(annotated) && annotated[annotated.Count - 2] is KeywordValue
                && TypeSyntax.Split(annotated) is (Symbol name, var type))
            {
                if (Evaluator.UnfitDefinition(name, type, form[2], Named(file, lists, unknown: true), Read) is { } wrong)
                    Report(wrong);
                if (resolver.Resolve(index.Offset(name.Position)) is not null
                    && Evaluator.ReadWithoutRunning(name.Name, BindingList.Build([annotated], default),
                        Named(file, lists)) is { Types.Each: [{ } defined] })
                    declaredAt[index.Offset(name.Position)] = defined;
                continue;
            }

            // Read only for how its fields' types are written; the form's own check says what is wrong with it.
            if (form is { Count: >= 3, First: Symbol { Name: "defrecord" } })
                foreach (var field in form.Skip(2).OfType<VectorValue>().SelectMany(v => BindingList.Items(v)!)
                             .OfType<List>().Where(TypeSyntax.IsAnnotated))
                {
                    try
                    {
                        TypeSyntax.Read(TypeSyntax.Split(field).Type, Named(file, lists));
                    }
                    catch (EvalException)
                    {
                    }
                }

            if (form is { Count: >= 3, First: Symbol { Name: "deftype" } })
            {
                try
                {
                    // Read only for the names that no type has, which are reported as they are found.
                    TypeSyntax.Read(Evaluator.ReadDeftype(form).Type, Named(file, lists, unknown: true));
                }
                catch (EvalException)
                {
                    // The shape of the form is reported by the form's own check.
                }

                continue;
            }

            if (Function(file, lists, form, unknown: true) is not var (closure, parameters)) continue;
            // A macro's body is what makes the code, not what a call of it gives.
            if (form.First is Symbol { Name: var definer } && Evaluator.Unprefixed(definer) != "defmacro"
                && Evaluator.UnfitResult(closure, form.Last(), Read) is { } result)
                Report(result);
            foreach (var wrong in Evaluator.UnfitDefaults(closure, Read)) Report(wrong);
            if (closure.Types is null) continue;
            foreach (var parameter in parameters.OfType<List>().Where(TypeSyntax.IsAnnotated))
            {
                var bare = TypeSyntax.Split(parameter).Parameter;
                if ((bare is List { IsEmpty: false } pair ? pair.First : bare) is Symbol symbol && symbol.Position.IsKnown
                    && closure.Parameters.IndexOf(symbol.Name) is >= 0 and var at && closure.Types?.Each[at] is { } declared
                    // Within the body the rest parameter is a sequence, and its type is that of each item.
                    && !(closure.IsVariadic && at == closure.Required + closure.OptionalCount))
                    declaredAt[index.Offset(symbol.Position)] = declared;
            }
        }

        // What is declared of a name, or of what a call gives.
        DeclaredParameter? DeclaredAs(SExprBase given)
        {
            if (given is List { IsEmpty: false, First: Symbol head } made)
            {
                if (!made.Position.IsKnown || !byStart.TryGetValue(index.Offset(head.Position), out var use)
                    || use.IsLocal || reassigned.Contains(use.Name))
                    return null;
                if (!callees.TryGetValue(use.Name, out var found)) callees[use.Name] = found = Callee(use.Name);
                // An async function gives a task, not what it declares.
                if (found is var (function, _)) return function.IsAsync ? null : function.Returns;
                if (!libraries.TryGetValue(use.Name, out var known)) libraries[use.Name] = known = Library(use.Name);
                return known?.Result is { } result ? new DeclaredParameter("the result", result, result.ToString(), default) : null;
            }

            if (given is not Symbol symbol) return null;
            if (!symbol.Position.IsKnown || reassigned.Contains(symbol.Name)
                || resolver.Resolve(index.Offset(symbol.Position)) is not { } resolution
                || resolution.Occurrences.Count(o => o.IsDeclaration) != 1)
                return null;
            return declaredAt.GetValueOrDefault(resolution.Declaration!.Range.Start);
        }

        var skipped = new Spans(Forms(text, syntax.Top, NotCalls.Contains).Concat(FrameVerbs(file, text, syntax.Top)));

        foreach (var (written, _, _, _) in resolver.Calls)
        {
            if (!written.Position.IsKnown) continue;
            var start = index.Offset(written.Position);
            var span = new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1);
            if (opaque.Holds(span) || skipped.Holds(span)
                || lists.At(start) is not { IsEmpty: false, First: Symbol head } form
                || !ReadsAValue.Contains(head.Name)
                || file.Definitions.Any(d => d.Name == head.Name))
                continue;

            if (head.Name == "def" && form.Count == 3 && IsNothing(form[2])) Report(Evaluator.NoResult(form[2]));
            if (head.Name == "let" && form.Count > 1)
            {
                var bindings = BindingList.Items(form[1]) ?? [];
                for (var i = 1; i < bindings.Count; i += 2)
                    if (IsNothing(bindings[i])) Report(Evaluator.NoResult(bindings[i]));
            }

            foreach (var test in ConditionsOf(head.Name, form))
                if (IsNothing(test)) Report(Evaluator.NoResult(test));
                else if (TypeSyntax.IsLiteral(test) && test is not BooleanValue)
                    Report(Evaluator.NotCondition(test, test, form));
                else if (test is Symbol symbol && DeclaredAs(symbol) is { } declared
                         && Evaluator.NeverBoolean(declared.Type))
                    Report(Evaluator.NotConditionType(symbol, form, declared));
        }

        bool IsNothing(SExprBase code) => Evaluator.GivesNothing(code)
            && file.Definitions.All(d => d.Name != ((Symbol)((List)code).First).Name);

        foreach (var (call, use) in CallSites(file, text, syntax, byStart, resolver, opaque))
        {
            if (use.IsLocal || reassigned.Contains(use.Name) || lists.At(call.Start) is not { } written) continue;
            if (!callees.TryGetValue(use.Name, out var callee)) callees[use.Name] = callee = Callee(use.Name);
            if (use.Name == "with" && callee is null && file.Definitions.All(d => d.Name != "with")) CopiedFields(written);
            if (callee is var (closure, macro))
            {
                // A macro is given a name as it is written, not what it stands for.
                foreach (var wrong in Evaluator.UnfitArguments(closure, written, Read, macro ? _ => null : DeclaredAs))
                    Report(wrong);
                if (closure.Rules is { } rules && Evaluator.BrokenRule(
                        CallSignature.Of(closure.Name ?? use.Name, closure.Written()) with { Rules = rules }, written) is { } broken)
                    Emit(broken.Diagnostic, broken.Position, broken.Detail, "argument-rule");
            }
            else if (!skipped.Holds(new TextRange(call.Start, call.End)))
            {
                if (!libraries.TryGetValue(use.Name, out var library)) libraries[use.Name] = library = Library(use.Name);
                if (library is null) continue;
                foreach (var wrong in Evaluator.UnfitArguments(library, written, Read, DeclaredAs))
                    Report(wrong);
            }
        }

        // The field names that with is given, where the record that is copied is certain.
        void CopiedFields(List call)
        {
            if (call.Count < 3) return;
            var of = call[1] is List { IsEmpty: false, First: Symbol made } && records.ContainsKey(made.Name)
                    && file.Definitions.All(d => d.Name != made.Name || d.Form is "defrecord" or "defunion")
                ? made.Name
                : call[1] is Symbol given && DeclaredAs(given)?.Type is NamedType { Name: ['r', 'e', 'c', 'o', 'r', 'd', ' ', .. var named] }
                    ? named
                    : null;
            if (of is null || !records.TryGetValue(of, out var fields)) return;
            for (var i = 2; i < call.Count; i += 2)
            {
                if (call[i] is not KeywordValue { Position.IsKnown: true } key || fields.Contains(key.Name)) continue;
                var diagnostic = Evaluator.UnknownFieldDiagnostic(of, fields, key);
                Emit(diagnostic, key.Position, diagnostic.Primary!.Text!, "unknown-field");
            }
        }

        // The signature of the library's function that a name calls, where the file has no other by it.
        CallSignature? Library(string name) =>
            _crossFile.OriginOf(file, name) is null && file.Definitions.All(d => d.Name != name)
            && (Session is null || Evaluator.ValueWithoutRunning(name, Session) == Evaluator.ValueWithoutRunning(name))
            && Evaluator.LibrarySignature(name) is { } signature && !Members().Contains(name)
                ? signature
                : null;

        // What a protocol or an interface names its functions is in no list of definitions.
        HashSet<string> Members()
        {
            if (members is not null) return members;
            members = new HashSet<string>(StringComparer.Ordinal);
            TypesOf(file, lists, new HashSet<TypeExpr>(ReferenceEqualityComparer.Instance), members);
            return members;
        }

        // What a name calls, where there is one thing that it can be.
        (ClosureValue Closure, bool Macro)? Callee(string name)
        {
            var origin = _crossFile.OriginOf(file, name);
            var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, name);
            var definitions = defining.Definitions.Where(d => d.Name == own && d.SymbolKind != 6).Take(2).ToList();
            if (definitions is [var definition])
            {
                if (definition.Broken) return null;
                var here = defining.Uri == file.Uri;
                var source = here ? lists : new SourceLists(defining.Text);
                var at = here ? index : new TextIndex(defining.Text);
                if (FormAt(source, definition.Start) is not { } form
                    || Function(defining, source, form, unknown: false) is not var (closure, _))
                    return null;
                return (here ? closure : Elsewhere(closure), definition.Form == "defmacro");
            }

            if (definitions.Count > 0 || !names.Complete && Session is null) return null;
            return Evaluator.ValueWithoutRunning(name, Session) switch
            {
                ClosureValue closure when closure.Types is not null || closure.Returns is not null || closure.Rules is not null
                    => (Elsewhere(closure), false),
                _ => null
            };
        }

        static List? FormAt(SourceLists source, int offset)
        {
            try
            {
                return source.At(offset);
            }
            catch (ParseException)
            {
                return null;
            }
        }

        // Where a type was declared in another text cannot be shown beside this one.
        static ClosureValue Elsewhere(ClosureValue closure) => closure with
        {
            Types = closure.Types is not { } types
                ? null
                : types with { Each = [.. types.Each.Select(d => d is null ? null : d with { At = default })] },
            Rules = closure.Rules is not { } rules ? null : [.. rules.Select(r => r with { At = default })],
            Returns = closure.Returns is { } returns ? returns with { At = default } : null
        };

        // The function that a form makes, where it declares types, with its parameters as written.
        (ClosureValue Closure, List Parameters)? Function(FileInfo from, SourceLists source, List form, bool unknown)
        {
            if (form is not { Count: >= 2, First: Symbol head }) return null;
            var word = Evaluator.Unprefixed(head.Name);
            if (word is "def") form = MetaClause.TakeDef(form).Left;
            if (word is "defmacro") form = MetaClause.Take(form, 2).Left;
            var (name, parameters) = word switch
            {
                _ when DefinitionHeads.IsDefn(word) && form.Count > DefnLayout.ParametersAt(form) =>
                    ((form[1] as Symbol)?.Name, TextDefinition.Parameters(form, word)),
                "defmacro" when form.Count > 2 => ((form[1] as Symbol)?.Name, TextDefinition.Parameters(form, word)),
                _ when DefinitionHeads.IsLambda(word) => (null, BindingList.Items(form[1])),
                _ when DefinitionHeads.IsDefine(word) && form[1] is List { IsEmpty: false } signature =>
                    ((signature.First as Symbol)?.Name, TextDefinition.Parameters(form, word)),
                // (def name (fn [a] a)) names what it defines.
                _ when DefinitionHeads.IsDefine(word) && form.Count == 3 && form[2] is List { Count: >= 2, First: Symbol lambda } made
                    && DefinitionHeads.IsLambda(Evaluator.Unprefixed(lambda.Name)) =>
                    ((form[1] as Symbol)?.Name, BindingList.Items(made[1])),
                _ => (null, null)
            };
            if (parameters is null) return null;
            var list = parameters as List ?? BindingList.Build([.. parameters], form.Position);
            // (def name (fn ...)) declares its rules inside the fn.
            var function = DefinitionHeads.IsDefine(word) && form is { Count: 3 } && form[2] is List lambdaForm ? lambdaForm : form;
            return Evaluator.ReadWithoutRunning(name ?? "the function", list, Named(from, source, unknown),
                    function.FirstOrDefault(DeclaredRules.IsDeclaration), ResultIn(word, form)) is { } read
                    && (read.Types is not null || read.Rules is not null || read.Returns is not null)
                ? (read with
                {
                    IsAsync = DefinitionHeads.IsAsync(word)
                        || function.First is Symbol lambdaHead && DefinitionHeads.IsAsync(Evaluator.Unprefixed(lambdaHead.Name))
                }, list)
                : null;
        }

        // What names mean as types in a file. Those of no type are reported where asked, if every name can be told.
        Func<Symbol, TypeExpr> Named(FileInfo from, SourceLists source, bool unknown = false)
        {
            return written =>
            {
                if (from.Uri == file.Uri && written.Position.IsKnown
                    && TypeSyntax.Canonical(written.Name) is var spelled && spelled != written.Name)
                    Spelled(written, spelled);
                if (!programs.TryGetValue(from.Uri, out var types))
                    programs[from.Uri] = types = TypesOf(from, source, enums);
                if (types.GetValueOrDefault(written.Name) is { } own) return own;
                if (Evaluator.TypeWithoutRunning(written, Session) is { } known) return known;
                var name = written.Name;
                // A full name may be of an assembly that is not loaded here.
                if (unknown && written.Position.IsKnown
                    && (name.StartsWith("lispish/", StringComparison.Ordinal)
                        || name.IndexOfAny(['.', '/']) < 0 && names.Complete && !names.Known.Contains(name)
                        && !_workspace.Files.Any(f => f.Definitions.Any(d => d.Name == name))))
                    Emit(Evaluator.UnknownTypeDiagnostic(written), written.Position, $"unknown type {name}", "unknown-type");

                return TypeExpr.Any;
            };
        }

        // A keyword written for an enum of the program names a member, however its letters are cased.
        SExprBase Read(SExprBase value, TypeExpr type)
        {
            if (value is not KeywordValue keyword) return value;
            var values = type is UnionType union ? union.Choices : [type];
            var member = DotNet.MemberNameOf(keyword.Name);
            return values.Where(enums.Contains).Cast<ValuesType>().SelectMany(t => t.Values).FirstOrDefault(v =>
                string.Equals(DotNet.MemberNameOf(((KeywordValue)v.Value).Name), member, StringComparison.OrdinalIgnoreCase))
                ?.Value ?? value;
        }
    }

    // The fields of each record that a file and what it requires declare, a union's cases among them.
    private Dictionary<string, IReadOnlyList<string>> RecordsOf(FileInfo file, SourceLists source)
    {
        var records = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var require in file.Requires)
            if (_workspace.Resolve(file, require) is { IsBuiltIn: false } module)
                Declared(new SourceLists(module.Text));
        Declared(source);
        return records;

        void Declared(SourceLists lists)
        {
            try
            {
                foreach (var form in lists.Forms.OfType<List>()) Visit(form);
            }
            catch (ParseException)
            {
            }
        }

        void Visit(List form)
        {
            if (form is { Count: >= 3, First: Symbol { Name: "defrecord" } } && form[1] is Symbol name
                && form.Skip(2).OfType<VectorValue>().FirstOrDefault() is { } fields)
                Record(name, BindingList.Items(fields)!);
            else if (form is { Count: >= 3, First: Symbol { Name: "defunion" } })
                foreach (var each in form.Skip(2).OfType<List>().Where(c => c is { IsEmpty: false, First: Symbol }))
                    Record((Symbol)each.First, each.Rest);
            foreach (var inner in form.OfType<List>()) Visit(inner);
        }

        void Record(Symbol name, IEnumerable<SExprBase> fields) =>
            records[name.Name] = [.. fields.Select(f => MetaClause.Strip(f).Bare)
                .Select(f => f is List { IsEmpty: false } typed ? typed.First : f).OfType<Symbol>().Select(s => s.Name)];
    }

    // The forms that bind or test a value.
    private static readonly HashSet<string> ReadsAValue =
        new(StringComparer.Ordinal) { "def", "let", "if", "when", "unless", "while", "not", "and", "or", "cond", "for", "doseq" };

    // The expressions that a form tests.
    private static IEnumerable<SExprBase> ConditionsOf(string head, List form)
    {
        var parts = form.ToArray();
        return head switch
        {
            "if" or "when" or "unless" or "while" or "not" => parts.Skip(1).Take(1),
            "and" or "or" => parts.Skip(1),
            "cond" => parts.Where((part, i) => i % 2 == 1 && part is not KeywordValue { Name: "else" }),
            "for" or "doseq" when parts.Length > 1 && BindingList.Items(parts[1]) is { } bindings =>
                bindings.Where((_, i) => i > 0 && bindings[i - 1] is KeywordValue { Name: "when" or "while" }),
            _ => []
        };
    }

    // The T of the ":returns T" that a definition's body starts with, perhaps after its doc.
    private static SExprBase? ResultIn(string word, List form)
    {
        var body = word == "defmacro" ? 3 : DefinitionHeads.IsDefn(word) ? DefnLayout.ParametersAt(form) + 1 : 2;
        // (def name (fn [a] :returns T a))
        if (DefinitionHeads.IsDefine(word) && form is { Count: 3 } && form[2] is List made && form[1] is Symbol)
            (form, body) = (made, 2);
        if (form.Count > body + 1 && form[body] is StringValue) body++;
        return DefnLayout.AfterReturns(form, body) > body ? form[body + 1] : null;
    }

    // The types that a file and what it requires declare, as read from their text.
    private Dictionary<string, TypeExpr> TypesOf(FileInfo file, SourceLists source, HashSet<TypeExpr> enums,
        HashSet<string>? members = null)
    {
        var types = new Dictionary<string, TypeExpr>(StringComparer.Ordinal);
        Declared(source);
        foreach (var require in file.Requires)
            if (_workspace.Resolve(file, require) is { IsBuiltIn: false } module)
                Declared(new SourceLists(module.Text));
        foreach (var (alias, full) in _crossFile.ImportedAliases(file))
            types.TryAdd(alias, new NamedType(full));
        return types;

        void Declared(SourceLists lists)
        {
            IReadOnlyList<SExprBase> forms;
            try
            {
                forms = lists.Forms;
            }
            catch (ParseException)
            {
                return;
            }

            foreach (var form in forms.OfType<List>()) Visit(form);
        }

        void Visit(List form)
        {
            foreach (var (alias, full) in TypeAliases.In(form))
                types.TryAdd(alias.Name, Evaluator.TypeWithoutRunning(new Symbol(full)) ?? TypeExpr.Any);
            if (form is { Count: >= 2, First: Symbol head } && form[1] is Symbol { Name: var name })
                switch (head.Name)
                {
                    case "defenum":
                        try
                        {
                            var set = new ValuesType(open: false, Evaluator.ReadDefenum(form).Values);
                            enums.Add(set);
                            types.TryAdd(name, set);
                        }
                        catch (EvalException)
                        {
                            types.TryAdd(name, TypeExpr.Any);
                        }

                        break;
                    case "deftype":
                        try
                        {
                            var written = Evaluator.ReadDeftype(form).Type;
                            var meant = TypeSyntax.Read(written, symbol => types.GetValueOrDefault(symbol.Name)
                                ?? Evaluator.TypeWithoutRunning(symbol, Session) ?? TypeExpr.Any);
                            var aliased = meant.Named(name);
                            // A name for an enum takes its members as the enum does.
                            if (enums.Contains(meant)) enums.Add(aliased);
                            types.TryAdd(name, aliased);
                        }
                        catch (EvalException)
                        {
                            types.TryAdd(name, TypeExpr.Any);
                        }

                        break;
                    // A record's name is no .NET type's, so that no literal is one.
                    case "defrecord": types.TryAdd(name, new NamedType("record " + name)); break;
                    case "defunion" or "defclass" or "definterface" or "defexception" or "defprotocol":
                        types.TryAdd(name, TypeExpr.Any);
                        break;
                }

            if (form is { Count: >= 3, First: Symbol { Name: "defprotocol" or "definterface" } })
                foreach (var member in form.Skip(2).OfType<List>().Where(m => !m.IsEmpty))
                    if (member.First is Symbol function) members?.Add(function.Name);

            foreach (var inner in form.OfType<List>()) Visit(inner);
        }
    }
}
