namespace Lispish.LanguageServer;

// The types that a file declares and can name, as read from text without running it.
internal sealed partial class Server
{
    /// <summary>
    /// The declarations that an open file can name, by each name it can write for them, as read from its text and that of
    /// what it requires. Null where the file is not open.
    /// </summary>
    internal IReadOnlyDictionary<string, TypeDef>? DeclarationsOf(string uri) =>
        _workspace.Find(uri) is not { } file
            ? null
            : Declarations(TypesOf(file, new SourceLists(file.Text))).ToDictionary(d => d.Name, d => d.Use.Definition);

    // Those of the types that lead to a declaration, in the order the types were read, so the file's own come first.
    private static IEnumerable<(string Name, TypeDefUse Use)> Declarations(IReadOnlyDictionary<string, TypeExpr> types) =>
        types.Select(t => (t.Key, Use: TypeDefs.Of(t.Value))).Where(t => t.Use is not null).Select(t => (t.Key, t.Use!));

    // How to name a type of a module that the file requires without naming it, or null where no module has one by that
    // name.
    private string? HowToName(FileInfo file, string written)
    {
        foreach (var require in file.Requires)
        {
            if (require.IsLoad || _workspace.Resolve(file, require) is not { IsBuiltIn: false, ModuleName: { } module } required)
                continue;
            var name = written.StartsWith($"{module}/", StringComparison.Ordinal) ? written[(module.Length + 1)..] : written;
            var declared = TypesOf(required, Parsed(required), null, null, isRoot: false, [], null).Own;
            if (!declared.Contains(name) || Evaluator.IsPrivateShape(name)) continue;
            if (!required.Exports.Any(e => e.TrimEnd('?') == name))
                return $"The module {module} does not export {name}. Add it to the module's export list.";
            if (require.Refer.FirstOrDefault(r => r.Name == name) is { } renamed)
                return $"The require of {module} renames {name}. Write {renamed.Local}.";
            var target = require.ByName ? module : $"\"{require.Target}\"";
            return require.Alias is { } alias
                ? $"Write {alias}/{name}, as the module {module} is required as {alias}."
                : $"The module {module} exports {name}. Refer to it in the require: (require {target} :refer ({name}))";
        }

        return null;
    }

    // What a file can name, and which of those names it declares itself.
    private sealed record FileTypes(Dictionary<string, TypeExpr> All, HashSet<string> Own, HashSet<string> Members);

    // Every file that is required is read for each check, so what it parses to is kept for as long as it is the same.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<FileInfo, SourceLists> _parsed = [];

    private SourceLists Parsed(FileInfo file) => _parsed.GetValue(file, static f => new SourceLists(f.Text));

    // The types that a file and what it requires declare, as read from their text.
    private Dictionary<string, TypeExpr> TypesOf(FileInfo file, SourceLists source,
        HashSet<string>? members = null, IReadOnlyDictionary<string, Constraint>? constraints = null) =>
        TypesOf(file, source, members, constraints, isRoot: true, [], null).All;

    // What a loaded file is read with is what the file that loads it declares, which it can name.
    private FileTypes TypesOf(FileInfo file, SourceLists source, HashSet<string>? members,
        IReadOnlyDictionary<string, Constraint>? constraints, bool isRoot, Dictionary<string, FileTypes> seen,
        Dictionary<string, TypeExpr>? loader)
    {
        // Filled as it is read, so a file that requires itself, however far round, sees what there is so far.
        if (seen.TryGetValue(file.Uri, out var known)) return known;
        var types = new Dictionary<string, TypeExpr>(StringComparer.Ordinal);
        var result = seen[file.Uri] = new FileTypes(types, new(StringComparer.Ordinal), new(StringComparer.Ordinal));
        TypeExpr? Known(string name) => types.GetValueOrDefault(name) ?? loader?.GetValueOrDefault(name);
        var module = file.ModuleName ?? "";
        // What a file that loads this one declares, or requires, is there when this one runs. Read first, as what is
        // declared here may name it.
        if (isRoot && SharingLoaders(file).ToList() is { Count: > 0 } sharing)
        {
            var theirs = sharing.SelectMany(from => TypesOf(from, Parsed(from), null, constraints, isRoot: false, seen, null).All)
                .GroupBy(t => t.Key, StringComparer.Ordinal);
            loader = new(StringComparer.Ordinal);
            // A name that two of them give different meanings is left alone.
            foreach (var named in theirs)
                if (sharing.Select(from => _crossFile.OriginOf(from, named.Key)).OfType<Origin>().Distinct().Count() <= 1)
                    loader[named.Key] = named.First().Value;
        }

        Declared(source);
        result.Own.UnionWith(types.Keys);
        members?.UnionWith(result.Members);
        foreach (var require in file.Requires)
            if (_workspace.Resolve(file, require) is { } required)
                Require(require, required);
        // Followed through every file that this one reaches, so asked once.
        if (isRoot)
        {
            foreach (var (alias, full) in _crossFile.ImportedAliases(file))
                types.TryAdd(alias, new NamedType(full));
            foreach (var (name, type) in loader ?? [])
                types.TryAdd(name, type);
        }

        return result;

        // A type's name goes with what a module exports of it, under the names that the require gives.
        void Require(RequireInfo require, FileInfo required)
        {
            var theirs = TypesOf(required, Parsed(required), null, constraints, isRoot: false, seen,
                require.IsLoad && required.ModuleName is null ? types : null);
            if (isRoot && !required.IsBuiltIn) members?.UnionWith(theirs.Members);
            var full = CrossFile.QualifierOf(file, require, required);
            foreach (var exported in required.Exports)
            {
                var name = exported.TrimEnd('?');
                if (!theirs.All.TryGetValue(name, out var type)) continue;
                foreach (var referred in require.Refer)
                    if (referred.Name == exported) types.TryAdd(referred.Local.TrimEnd('?'), type);
                if (require.Alias is { } alias) types.TryAdd($"{alias}/{name}", type);
                if (full is not null) types.TryAdd($"{full}/{name}", type);
            }

            // What a file that is no module declares is shared with the file that loads it.
            if (required.IsBuiltIn || required.ModuleName is not null) return;
            foreach (var name in theirs.Own) types.TryAdd(name, theirs.All[name]);
        }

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

        // A private type of the language's own, which its shipped modules name.
        TypeExpr? Shared(string name) =>
            file.ModuleName is { } own && Libraries.IsReserved(own) ? Evaluator.SharedShape(name) : null;

        // What a name means within a declaration, asked once every declaration has been read.
        TypeExpr Meaning(Symbol symbol) => Known(symbol.Name) switch
        {
            // An enum is named where a declaration writes it, not spelled out as its values.
            ValuesType { IsEnum: true } => new NamedType(symbol.Name),
            { } own => own,
            _ => Evaluator.TypeWithoutRunning(symbol, Session) ?? new NamedType(symbol.Name)
        };

        Constraint? Rule(string name) => constraints?.GetValueOrDefault(name);

        TypeExpr Field(Symbol symbol) => Known(symbol.Name)
            ?? Evaluator.TypeWithoutRunning(symbol, Session) ?? TypeExpr.Any;

        IReadOnlyList<RecordField> FieldsOf(List record) => TextTypes.Fields(record, Field, placed: isRoot);

        WrittenRecord CaseRecord(string name, List written) => new(name,
            new Lazy<IReadOnlyList<RecordField>>(() => TextTypes.FieldsIn(TypeDefs.SplitCase(written).Fields, Field, placed: isRoot)));

        void Union(List form, string name, IReadOnlyList<string> variables)
        {
            var written = form.Skip(2).Where(c => !MetaClause.Is(c)).ToList();
            var cases = written.OfType<List>()
                .Where(c => c is { IsEmpty: false, First: Symbol }).ToList();
            var symbols = written.OfType<Symbol>().ToList();
            if (cases.Count == 0)
            {
                var choice = TypeDef.Choice(module, name,
                    () => [.. symbols.Select(s => TypeDefs.Read(s, [], Meaning, Rule))]);
                types.TryAdd(name, symbols.Count == 0 ? TypeExpr.Any : TypeExpr.Any.Declaring(new(choice, [])));
                return;
            }

            var sum = TypeDef.Sum(module, name, variables, () => TypeDefs.Cases(cases, variables, Meaning, Rule));
            // Each case of a union of records is a record. One that is named as its union is comes first.
            foreach (var each in cases)
            {
                var of = ((Symbol)each.First).Name;
                types.TryAdd(of, CaseRecord(of, each).Declaring(new(sum, [], of == name ? null : of)));
            }

            types.TryAdd(name, variables.Count > 0 ? sum.Reference() : TypeExpr.Any.Declaring(new(sum, [])));
        }

        void Visit(List form)
        {
            // What is written wrongly is said by the form's own check.
            if (DistinctTypes.TryAsRecord(form) is not { } read) return;
            form = read;

            foreach (var (alias, full) in TypeAliases.In(form))
                types.TryAdd(alias.Name, Evaluator.TypeWithoutRunning(new Symbol(full)) ?? TypeExpr.Any);
            if (form is { Count: >= 2, First: Symbol head } && form[1] is Symbol written_)
            {
                var (name, variables) = GenericName.Split(written_.Name);
                switch (head.Name)
                {
                    case "defenum":
                        try
                        {
                            var set = new ValuesType(open: false, Evaluator.ReadDefenum(form).Values) { EnumName = name };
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
                            var meant = TypeSyntax.Read(written, symbol => variables.Contains(symbol.Name)
                                ? new TypeVariable(symbol.Name)
                                : Known(symbol.Name)
                                  ?? Evaluator.TypeWithoutRunning(symbol, Session)
                                  ?? Shared(symbol.Name) ?? TypeExpr.Any,
                                Rule, _ => { });
                            types.TryAdd(name, variables.Count > 0
                                ? new GenericType(name, variables, meant)
                                : meant.Named(name));
                        }
                        catch (EvalException)
                        {
                            types.TryAdd(name, TypeExpr.Any);
                        }

                        break;
                    // A record's name is no .NET type's, so that no literal is one.
                    case "defrecord":
                        var (record, declaredFields) = (name, form);
                        var declaration = TypeDef.Record(module, record,
                            () => TypeDefs.Fields(Evaluator.WrittenFields(declaredFields), [], Meaning, Rule));
                        types.TryAdd(name, new WrittenRecord(record,
                                new Lazy<IReadOnlyList<RecordField>>(() => FieldsOf(declaredFields)))
                            .Declaring(new(declaration, [])));
                        break;
                    case "defunion":
                        Union(form, name, variables);
                        break;
                    // A built-in type's name stays the type's, as it does when the program runs.
                    case "defserver" when !BuiltInType.All.ContainsKey(name):
                        var served = form;
                        types.TryAdd(name, new ServerType(new ServerDefinition(name, module,
                            () => ReplyClause.In(served, Meaning, Rule))));
                        break;
                    case "defclass" or "definterface" or "defexception":
                        types.TryAdd(name, TypeExpr.Any);
                        break;
                    // What satisfies it can be added to, so only strict mode says that a value does not.
                    case "defprotocol":
                        types.TryAdd(name, new DeclaredProtocol(name, name,
                            new BuiltinFunction(name, (_, _) => BooleanValue.True)));
                        break;
                }
            }

            if (form is { Count: >= 3, First: Symbol { Name: "defprotocol" or "definterface" } })
                foreach (var member in form.Skip(2).OfType<List>().Where(m => !m.IsEmpty))
                    if (member.First is Symbol function) result.Members.Add(function.Name);

            foreach (var inner in form.OfType<List>()) Visit(inner);
        }
    }
}
