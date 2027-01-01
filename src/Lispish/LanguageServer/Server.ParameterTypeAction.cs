namespace Lispish.LanguageServer;

// A rewrite that declares every bare parameter of a function whose type its body settles.
internal sealed partial class Server
{
    private IEnumerable<Refactoring> DeclareParameterTypes(string uri, string text, int start, int end)
    {
        var syntax = Syntax.Of(text);
        // Offered from the start of a function to the end of its parameters, where what it would change is.
        var at = syntax.Top.FirstOrDefault(n => n is { Head: { } head }
            && DefinitionHeads.IsDefn(Evaluator.Unprefixed(text[head.Start..head.End]))
            && n.Children.FirstOrDefault(c => c.Kind == NodeKind.Vector) is { } written && start <= written.End && end >= n.Start);
        if (at is null || _workspace.Find(uri) is not { } file) yield break;

        var edits = new System.Collections.Generic.List<(int From, int To, string NewText)>();
        var said = new System.Collections.Generic.List<string>();
        Ask(file, text, (context, lists) =>
        {
            if (lists.At(at.Start) is not { } form) return null;
            form = MetaClause.TakeDef(form).Left;
            var place = DefnLayout.ParametersAt(form);
            if (form.Count <= place + 1) return null;
            context.Need(form.Last());
            var demands = new ParameterDemands(context);
            foreach (var parameter in BindingList.Items(form[place]) ?? List.Empty)
            {
                if (parameter is Symbol { Name: ['&', ..] }) break;
                if (parameter is Symbol name && context.DeclarationOf(name) is { } declaration) demands.Bare(declaration, name);
            }

            foreach (var code in form.Skip(place + 1)) demands.Read(code);
            var index = new TextIndex(text);
            foreach (var (name, type) in demands.Settled())
            {
                // A function of another module may take a type that this file has no name for.
                if (!NamesIn(type).All(n => Writable(file, n.Name))) continue;
                var from = index.Offset(name.Position);
                edits.Add((from, from + name.Name.Length, $"({name.Name} :type {type})"));
                said.Add($"{name.Name} as {type}");
            }

            return null;
        });
        if (edits.Count > 0)
            yield return new Refactoring($"Declare {Suggest.Join(said, "and")}", "refactor.rewrite", [.. edits]);
    }

    // Whether a name means something where it would be written in a file: its own, one that it refers, or one of a file
    // that it requires which is no module.
    private bool Writable(FileInfo file, string name) =>
        BuiltInType.All.ContainsKey(name) || file.Named(name).Any()
        || file.Requires.Any(require => _workspace.Resolve(file, require) is { } required
            && (require.Refer.Any(referred => referred.Local.TrimEnd('?') == name)
                || required.ModuleName is null && required.Named(name).Any()));

    // The names of the types that a type is made of, outermost first, each with the module that declares it.
    private static IEnumerable<(string Module, string Name)> NamesIn(TypeExpr type)
    {
        // A union is read as a choice of its own, which nothing declares.
        if (type is not UnionType && TypeDefs.Of(type) is { } use)
            return use.Arguments.SelectMany(NamesIn).Prepend((use.Definition.Module, use.Definition.Name));
        return type switch
        {
            DeclaredProtocol { Protocol: var protocol } => [("", protocol)],
            DeclaredType declared => [(declared.Module, declared.Name)],
            NamedType named => named.Arguments.SelectMany(NamesIn).Prepend(("", named.Name)),
            UnionType union => union.Choices.SelectMany(NamesIn),
            TupleType tuple => tuple.Items.SelectMany(NamesIn),
            _ => []
        };
    }

    // What the calls in a function's body ask of its parameters.
    private sealed class ParameterDemands(CheckContext context)
    {
        private readonly Dictionary<int, Symbol> _bare = [];
        private readonly Dictionary<int, System.Collections.Generic.List<TypeExpr>> _wanted = [];

        // The parameters that the body tests or assigns, which may be of more than one type.
        private readonly HashSet<int> _open = [];

        // The forms that run some of what is written in them only sometimes, after their first part.
        private static readonly HashSet<string> Branching = new(StringComparer.Ordinal)
            { "if", "when", "unless", "while", "cond", "case", "and", "or", "match", "??", "if-let", "when-let" };

        // The forms that may run nothing of their body.
        private static readonly HashSet<string> Later = new(StringComparer.Ordinal)
            { "for", "doseq", "dotimes", "try", "receive", "go", "cond->", "cond->>", "some->", "some->>" };

        public void Bare(int declaration, Symbol name) => _bare[declaration] = name;

        public void Read(SExprBase code)
        {
            switch (code)
            {
                case VectorValue vector:
                    foreach (var item in vector.Items) Read(item);
                    break;
                case SetValue set:
                    foreach (var item in set.Items) Read(item);
                    break;
                case MapValue map:
                    foreach (var entry in map.Items) { Read(entry.Key); Read(entry.Value); }
                    break;
                case List { IsEmpty: false } list:
                    Call(list);
                    break;
                case Symbol symbol when Held(symbol) is { } at && context.Inference.Narrows(symbol):
                    _open.Add(at);
                    break;
            }
        }

        private int? Held(SExprBase code) =>
            code is Symbol { Position.IsKnown: true } symbol && context.DeclarationOf(symbol) is { } at && _bare.ContainsKey(at)
                ? at
                : null;

        private void Call(List call)
        {
            if (call.First is not Symbol head)
            {
                foreach (var item in call) Read(item);
                return;
            }

            var word = Evaluator.Unprefixed(head.Name);
            if (word is "quote" or "quasiquote") return;
            if (head.Name is "->" or "->>" && call.Count > 2 && context.TypeSource.IsLanguage(head))
            {
                Read(call[1]);
                foreach (var (_, step, _) in Steps(call, head.Name == "->>")) Call(step);
                return;
            }

            // A parameter that is tested, as itself or by a function, may be of another type or nil.
            if (word.EndsWith('?') || word == "set!" || Branching.Contains(word))
                foreach (var item in call.Rest)
                    if (Held(item) is { } tested) _open.Add(tested);

            if (head.Position.IsKnown) Demand(head, call);
            // What a branch or a body asks for is asked only where it runs, so only the test is read.
            if (Branching.Contains(word))
            {
                if (call.Count > 1) Read(call[1]);
                return;
            }

            if (Later.Contains(word) || DefinitionHeads.IsLambda(word)) return;
            foreach (var item in call) Read(item);
        }

        private void Demand(Symbol head, List call)
        {
            switch (context.TypeSource.CalleeOf(head))
            {
                case Callable.Program { Closure: { Types: { } declared } closure }:
                    foreach (var (place, argument) in Evaluator.Placed(closure, call))
                        if (declared.Each[place] is { } wanted) Ask(argument, wanted.Type);
                    break;
                case Callable.Library { Signature: var signature }:
                    foreach (var (_, wanted, argument) in Evaluator.Placed(signature, call)) Ask(argument, wanted);
                    break;
                case Callable.Constructor { Record: var record }:
                    var values = call.Rest.ToArray();
                    for (var i = 0; i < values.Length && i < record.Fields.Count; i++) Ask(values[i], record.Fields[i].Type);
                    break;
            }
        }

        private void Ask(SExprBase argument, TypeExpr wanted)
        {
            if (Held(argument) is not { } at || wanted.Equals(TypeExpr.Any) || Unify.HasVariables(wanted)
                || wanted is NamedType { Name: "Object" }) return;
            if (!_wanted.TryGetValue(at, out var all)) _wanted[at] = all = [];
            all.Add(wanted);
        }

        // The parameters that one of what is asked of them satisfies all of, with that type.
        public IEnumerable<(Symbol Name, TypeExpr Type)> Settled()
        {
            foreach (var (at, name) in _bare.OrderBy(b => b.Key))
                if (!_open.Contains(at) && _wanted.TryGetValue(at, out var all)
                    && all.FirstOrDefault(one => all.All(other => Relations.Fits(one, other))) is { } type)
                    yield return (name, type);
        }
    }
}
