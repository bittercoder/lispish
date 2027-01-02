namespace Lispish;

// What a function does besides giving a result, worked out from the code of it and of what it calls. Nothing of the
// program is run: only the language's own macros are expanded. What cannot be told is unknown.
public sealed partial class Evaluator
{
    // The names that code has bound, each with what is known of it.
    private sealed class Locals
    {
        // A value that nothing is known of, and a function that is written where it is bound. Other numbers are the
        // places of parameters.
        public const int Plain = -1, Written = -2;

        private readonly Dictionary<string, int> _names;

        // The .NET types that are certain, of the parameters that declare one.
        private readonly Dictionary<string, Type> _types;

        public Locals() => (_names, _types) = (new(StringComparer.Ordinal), new(StringComparer.Ordinal));

        public Locals(Locals around) =>
            (_names, _types) = (new(around._names, StringComparer.Ordinal), new(around._types, StringComparer.Ordinal));

        public bool Contains(string name) => _names.ContainsKey(name);

        public int this[string name] => _names[name];

        public void Bind(string name, int known = Plain, Type? type = null)
        {
            _names[name] = known;
            if (type is null) _types.Remove(name);
            else _types[name] = type;
        }

        public Type? TypeOf(string name) => _types.GetValueOrDefault(name);
    }

    private sealed class EffectWalk(Evaluator evaluator, DotNetDeclarations declared)
    {
        // Whether what is found decides what an editor runs, so that only what it may believe counts.
        public bool Running { get; init; }

        // A function whose body is being looked at: the parameters that it calls, by their places, and the calls of
        // itself, whose arguments in those places are looked at once all of them are known.
        private sealed class Frame
        {
            public SortedSet<int> Of { get; } = [];

            public List<(SExprBase[] Arguments, Environment Env, Locals Locals, string Caller)> Again { get; } = [];
        }

        private readonly Dictionary<ClosureValue, Frame> _walking = new(ReferenceEqualityComparer.Instance);
        private Frame? _frame;
        private readonly List<Cause> _causes = [];

        // What has been found in each function that was looked at to the end, so that it is looked at once.
        private readonly Dictionary<ClosureValue, (Cause[] Causes, int[] Of)> _done = new(ReferenceEqualityComparer.Instance);

        // Functions that call one another in many ways are not followed for ever.
        private int _left = 2000;
        private int _calledBack;

        // A function that is being defined, whose name may still have what it had before.
        private ClosureValue? _self;

        // The names that are bound to atoms in a text that has not run.
        public IReadOnlySet<string> Atoms { get; init; } = new HashSet<string>();

        // Whether a name that nothing has yet is passed over, as it may be defined further on.
        public bool SkipsUndefined { get; init; }

        // The parameters of the function asked about that it calls.
        private readonly List<string> _of = [];

        public Effects Found => new([.. _causes], [.. _of]);

        // The function asked about, whose parameters are what its effects may be of.
        public void Asked(ClosureValue closure, string name)
        {
            _self = closure;
            _of.AddRange(Closure(closure, name).Select(i => closure.Parameters[i].TrimEnd()));
        }

        // The .NET type that a parameter of the declared type holds; a generic one as its definition.
        private static Type? CertainType(NamedType typed, Environment env) =>
            typed.Name == "String" ? typeof(string)
            : NamedDotNetType(typed.Arguments.Count == 0
                ? typed.Name
                : $"{typed.Name}<{new string(',', typed.Arguments.Count - 1)}>", env);

        // Looks at a body, and gives the places of the parameters that it calls.
        private IReadOnlyCollection<int> Closure(ClosureValue closure, string caller)
        {
            if (_done.TryGetValue(closure, out var known))
            {
                _causes.AddRange(known.Causes);
                return known.Of;
            }

            if (_left-- <= 0)
            {
                Add(Effect.Unknown, caller, "more functions than can be followed", default);
                return [];
            }

            var (from, calledBack) = (_causes.Count, _calledBack);
            var frame = new Frame();
            var outer = _frame;
            _walking.Add(closure, frame);
            _frame = frame;
            if (closure.IsAsync) Add(Effect.Unknown, caller, "an async function", default);
            // A where test runs when the function is called.
            if (closure.Types?.Each.Any(t => t is not null && CallSignature.IsTested(t.Type)) == true
                || closure.Returns is { } returns && CallSignature.IsTested(returns.Type))
                Add(Effect.Unknown, caller, "a where test", closure.DefinedAt);
            foreach (var declared in closure.Types?.Each ?? [])
                if (declared is not null) Accepting(declared.Type, declared.Admission, caller, closure.DefinedAt);
            var locals = new Locals();
            for (var i = 0; i < closure.Parameters.Length; i++)
                locals.Bind(closure.Parameters[i].TrimEnd(), i < closure.Required ? i : Locals.Plain,
                    closure.Types?.Each.ElementAtOrDefault(i)?.Type is NamedType typed
                        ? CertainType(typed, closure.Environment)
                        : null);
            foreach (var fallback in closure.Defaults.IsDefaultOrEmpty ? [] : closure.Defaults)
                if (fallback is not null) Code(fallback, closure.Environment, locals, caller);
            foreach (var form in closure.Body) Code(form, closure.Environment, locals, caller);

            // A call of itself may pass another function where one is called.
            var looked = new HashSet<(int, int)>();
            bool found;
            do
            {
                found = false;
                for (var call = 0; call < frame.Again.Count; call++)
                    foreach (var place in frame.Of.ToArray())
                    {
                        var again = frame.Again[call];
                        if (place >= again.Arguments.Length || !looked.Add((call, place))) continue;
                        Function(again.Arguments[place], again.Env, again.Locals, again.Caller);
                        found = true;
                    }
            }
            while (found);

            _walking.Remove(closure);
            _frame = outer;
            // Keeps the first cause of each kind, for the message.
            var causes = _causes.Skip(from).DistinctBy(c => (c.Effect, c.Repeats, c.At, c.Called)).ToArray();
            _causes.RemoveRange(from, _causes.Count - from);
            _causes.AddRange(causes);
            // What a function that calls back to one around it does is not all known until that one is done.
            if (calledBack == _calledBack) _done[closure] = (causes, [.. frame.Of]);
            return frame.Of;
        }

        // What calling a value does, where the value is what a function was given to call.
        private void Function(SExprBase given, Environment env, Locals locals, string caller)
        {
            switch (given)
            {
                // Its body was looked at where it was written.
                case List { IsEmpty: false, First: Symbol { Name: "fn" or "lambda" } }:
                    break;
                case List list:
                    Add(Effect.Unknown, caller, "a function that is only known when it runs", list.Position);
                    break;
                case Symbol symbol when locals.Contains(symbol.Name):
                    var place = locals[symbol.Name];
                    if (place == Locals.Written) break;
                    if (_frame is not null && place >= 0) _frame.Of.Add(place);
                    else Add(Effect.Unknown, caller, $"{symbol.Name}, which it is given", symbol.Position);
                    break;
                // Called with nothing, so that one that is given a function in turn cannot be told.
                // With no call written, any of its overloads may be.
                case Symbol { Package: not null } member:
                    Member(member, null, env, locals, caller, member.Position);
                    break;
                case Symbol symbol:
                    Call(new List([symbol]) { Position = symbol.Position }, env, locals, caller);
                    break;
            }
        }

        // The functions that a call passes where the function called will call them.
        private void Passed(IEnumerable<int> places, List call, Environment env, Locals locals, string caller)
        {
            var arguments = call.Rest.ToArray();
            foreach (var place in places)
                if (place < arguments.Length) Function(arguments[place], env, locals, caller);
                else Add(Effect.Unknown, caller, "a function that is only known when it runs", call.Position);
        }

        private void Add(Effect effect, string caller, string callee, SourcePosition at, bool repeats = false) =>
            _causes.Add(new Cause(effect, repeats, [(caller, callee)], at));

        public void Code(SExprBase code, Environment env, Locals locals, string caller)
        {
            if (!System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
            {
                Add(Effect.Unknown, caller, "code that is nested too deeply", code.Position);
                return;
            }

            switch (code)
            {
                case Symbol symbol when StaticMember(symbol, env, locals) is { } member:
                    Member(member, null, env, locals, caller, symbol.Position);
                    break;
                case Symbol symbol when !locals.Contains(symbol.Name) && IsDotNet(symbol.Name) && !env.TryLookup(symbol.Name, out _):
                    Add(Effect.Unknown, caller, symbol.Name, symbol.Position);
                    break;
                case VectorValue vector:
                    foreach (var item in vector.Items) Code(item, env, locals, caller);
                    break;
                case SetValue set:
                    foreach (var item in set.Items) Code(item, env, locals, caller);
                    break;
                case MapValue map:
                    foreach (var (key, value) in map.Items)
                    {
                        Code(key, env, locals, caller);
                        Code(value, env, locals, caller);
                    }

                    break;
                case List { IsEmpty: false } list:
                    Call(list, env, locals, caller);
                    break;
            }
        }

        private static bool IsDotNet(string name) =>
            name.Contains(':') || name.Contains('.') && name != "..." || name.Length > 0 && char.IsUpper(name[0]);

        private void Call(List call, Environment env, Locals locals, string caller)
        {
            var at = call.Position;
            var arguments = call.Rest;
            void Arguments()
            {
                foreach (var argument in arguments) Code(argument, env, locals, caller);
            }

            if (call.First is not Symbol { Name: var name } head)
            {
                // A keyword, a map or a set that is called only looks up.
                if (call.First is List { IsEmpty: false, First: Symbol { Name: "fn" or "lambda" } })
                    Code(call.First, env, locals, caller);
                else if (call.First is not (KeywordValue or MapValue or SetValue))
                    Add(Effect.Unknown, caller, "a function that is only known when it runs", at);
                Arguments();
                return;
            }

            if (head.Position.IsKnown) at = head.Position;
            // A .NET member, as Type:Member, Type.Member or (.Member receiver ...).
            var member = StaticMember(head, env, locals);
            if (member is not null)
            {
                Member(member, call, env, locals, caller, at);
                Arguments();
                return;
            }

            if (DotNet.IsMemberName(name) && !locals.Contains(name) && !env.TryLookup(name, out _))
            {
                Instance(name[1..], call, env, locals, caller, at);
                Arguments();
                return;
            }

            if (locals.Contains(name))
            {
                Function(head, env, locals, caller);
                Arguments();
                return;
            }

            var bound = env.TryLookup(name, out var value);
            if (_self is { Name: { } self } && self == name) (bound, value) = (true, _self);
            if (!bound)
            {
                if (SpecialFormOf(name) is not null) Form(name, call, env, locals, caller, at);
                else
                {
                    if (!SkipsUndefined || IsDotNet(name) || name.StartsWith('.'))
                        Add(Effect.Unknown, caller, name, at);
                    Arguments();
                }

                return;
            }

            if (value is MacroValue macro)
            {
                Expanded(macro, call, env, locals, caller, name, at);
                return;
            }

            var library = evaluator.IsLibrarys(Unprefixed(name), value);
            // A method that a program adds to one of the language's generic functions is run by it.
            if (value is GenericFunction generic)
                foreach (var body in generic.ClosureBodies)
                    if (!library || body.Environment != evaluator._core) Named(body, name, call, env, locals, caller, at);
            var mark = library ? EffectTable.Of(Unprefixed(name)) : null;
            if (value is BuiltinFunction { Makes: { } made })
                foreach (var field in made.Types)
                    if (field is not null) Accepting(field.Type, field.Admission, caller, at);
            if (mark is not null) Marked(mark, call, env, locals, caller, name, at);
            else if (value is ClosureValue closure) Named(closure, name, call, env, locals, caller, at);
            // What defrecord makes only makes and tests records, unless a field has a test of the program's.
            else if (value is BuiltinFunction { Tests: not null }
                     || value is BuiltinFunction { Makes: { } record }
                     && !record.Types.Any(t => t is not null && CallSignature.IsTested(t.Type))) { }
            else if (value is not GenericFunction) Add(Effect.Unknown, caller, name, at);
            Arguments();
        }

        // The Type:Member that a symbol is or, written Type.Member, stands for.
        private static Symbol? StaticMember(Symbol symbol, Environment env, Locals locals) =>
            symbol.Package is not null ? symbol
            : !locals.Contains(symbol.Name) && MayBeChain(symbol) && !env.TryLookup(symbol, out _)
              && DotChain(symbol, env) is { StaticRoot: true, Links.Length: 0 } chain ? chain.Root : null;

        // A static member, called or, with no call, read.
        private void Member(Symbol symbol, List? call, Environment env, Locals locals, string caller, SourcePosition at)
        {
            var written = symbol.ToSyntax();
            var type = symbol.Package is { } package ? NamedDotNetType(ExpandTypeName(package, symbol, env), env) : null;
            var name = symbol.Name.Split('<')[0];
            Claimed(type, name, call is null ? null : call.Count - 1, call, 1, env, locals, caller, written, at);
        }

        // (.Member receiver ...), where the receiver's type is certain.
        private void Instance(string name, List call, Environment env, Locals locals, string caller, SourcePosition at)
        {
            var type = call.Count < 2 ? null : call[1] switch
            {
                StringValue => typeof(string),
                Symbol { Package: null } receiver => locals.TypeOf(receiver.Name),
                _ => null
            };
            name = name.Split('<')[0];
            // A class that can be derived from may have other methods when it runs.
            if (Running && type is { IsSealed: false }) type = null;
            Claimed(type, name, call.Count - 2, call, 2, env, locals, caller, "." + name, at);
        }

        private void Claimed(Type? type, string name, int? arguments, List? call, int first, Environment env,
            Locals locals, string caller, string written, SourcePosition at)
        {
            var definition = type is null ? null : DotNetDeclarations.Definition(type);
            var said = definition is null ? null : declared.Of(definition, name, arguments);
            if (said is null || Running && !declared.MayRun(definition!, name, arguments))
            {
                Add(Effect.Unknown, caller, written, at);
                return;
            }

            if (said.Effect != "pure") Add(said.Effect == "reads" ? Effect.Reads : Effect.Effects, caller, written, at);
            if (call is null) return;
            var given = call.Skip(first).ToArray();
            foreach (var place in said.Calls)
                if (place < given.Length) Function(given[place], env, locals, caller);
        }

        private void Marked(string mark, List call, Environment env, Locals locals, string caller, string name,
            SourcePosition at)
        {
            // The function that changes what is held is called here.
            if (name is "swap!" or "commute!" && call.Count > 2) Function(call[2], env, locals, caller);
            if (mark == "pure") return;
            if (mark == "given")
            {
                Passed([0], call, env, locals, caller);
                return;
            }

            // An atom is no part of a transaction, so a change to one is made again by a retry.
            var repeats = mark == "repeats" || name is "swap!" or "reset!" or "compare-and-set!" && call.Count > 1
                && call[1] is Symbol target && !locals.Contains(target.Name)
                && (Atoms.Contains(target.Name) || env.TryLookup(target.Name, out var held) && held is AtomCell);
            Add(mark == "reads" ? Effect.Reads : Effect.Effects, caller, name, at, repeats);
        }

        private object? KeyNamed(Symbol type, Environment env)
        {
            try
            {
                return Conversions.KeyOf(evaluator.ReadType(type, env));
            }
            catch (EvalException)
            {
                return null;
            }
        }

        // What :accepts may run on the way in.
        private void Accepting(TypeExpr wanted, Admission? admission, string caller, SourcePosition at)
        {
            foreach (var acceptance in admission?.Accepts ?? [])
                if (acceptance.Function is ClosureValue converter)
                    Converting(converter, "the converter", caller, at);
                else if (acceptance.Converter is null && Conversions.KeyOf(acceptance.Type) is { } from)
                    foreach (var choice in ImplicitConversion.Choices(wanted))
                        if (Conversions.KeyOf(choice) is { } to)
                            foreach (var own in evaluator._conversions.Taking(from, to))
                                Converting(own, caller, at);
        }

        private void Converting(UserConversion conversion, string caller, SourcePosition at)
        {
            if (conversion.Function is ClosureValue closure)
                Converting(closure, $"the conversion from {conversion.From} to {conversion.To}", caller, at);
        }

        private void Converting(ClosureValue closure, string name, string caller, SourcePosition at)
        {
            if (_walking.TryGetValue(closure, out var walked))
            {
                if (walked != _frame) _calledBack++;
                return;
            }

            var from = _causes.Count;
            Closure(closure, name);
            for (var i = from; i < _causes.Count; i++)
                _causes[i] = _causes[i] with { At = at, Chain = [(caller, name), .. _causes[i].Chain] };
        }

        // The causes within a function, each as reached through the call of it.
        private void Named(ClosureValue closure, string name, List call, Environment env, Locals locals,
            string caller, SourcePosition at)
        {
            if (_walking.TryGetValue(closure, out var walked))
            {
                if (walked != _frame) _calledBack++;
                walked.Again.Add((call.Rest.ToArray(), env, locals, name));
                return;
            }

            var from = _causes.Count;
            var places = Closure(closure, name);
            // What the language's own functions call is nothing that the reader wrote.
            var own = closure.Environment.ModuleName?.StartsWith("lispish.", StringComparison.Ordinal) == true
                || ReferenceEquals(closure.Environment, evaluator._core);
            for (var i = from; i < _causes.Count; i++)
                _causes[i] = _causes[i] with { At = at, Chain = [(caller, name), .. own ? [] : _causes[i].Chain] };
            Passed(places, call, env, locals, caller);
        }

        private void Expanded(MacroValue macro, List call, Environment env, Locals locals, string caller,
            string name, SourcePosition at)
        {
            if (!IsBuiltInMacro(macro))
            {
                Add(Effect.Unknown, caller, $"the macro {name}", at);
                return;
            }

            // What runs once, after a commit, is not run again by a retry.
            var once = name == "after-commit";
            var from = _causes.Count;
            SExprBase expansion;
            try
            {
                expansion = evaluator.Expand(macro, call, env);
            }
            catch (EvalException)
            {
                Add(Effect.Unknown, caller, name, at);
                return;
            }

            Code(expansion, env, locals, caller);
            if (once)
                for (var i = from; i < _causes.Count; i++)
                    _causes[i] = _causes[i] with { Repeats = false };
        }

        private void Form(string name, List call, Environment env, Locals locals, string caller, SourcePosition at)
        {
            var mark = EffectTable.Of(name);
            var items = call.Rest.ToArray();
            switch (name)
            {
                case "quote" or "declare":
                    return;
                case "quasiquote":
                    foreach (var item in items) Unquoted(item);
                    return;
                case "let" when items.Length > 0 && BindingList.Items(items[0]) is { } bindings:
                    var inner = new Locals(locals);
                    for (var i = 0; i + 1 < bindings.Count; i += 2)
                    {
                        var function = bindings[i] is Symbol
                            && bindings[i + 1] is List { IsEmpty: false, First: Symbol { Name: "fn" or "lambda" } };
                        // One that calls itself is bound before its body is looked at.
                        if (function) inner.Bind(((Symbol)bindings[i]).Name, Locals.Written);
                        Code(bindings[i + 1], env, inner, caller);
                        if (function) continue;
                        Bind(bindings[i], inner);
                        Defaults(bindings[i], env, inner, caller);
                    }

                    foreach (var item in items.Skip(1)) Code(item, env, inner, caller);
                    return;
                case "fn" or "lambda":
                    var bound = new Locals(locals);
                    var first = items.Length > 1 && items[0] is Symbol ? 1 : 0;
                    if (items.Length <= first) return;
                    Bind(items[first], bound);
                    if (bound.Contains("where")) Add(Effect.Unknown, caller, "a where test", at);
                    Defaults(items[first], env, bound, caller);
                    foreach (var item in items.Skip(first + 1)) Code(item, env, bound, caller);
                    return;
                case "set!":
                    var local = items.Length > 0 && items[0] is Symbol target && locals.Contains(target.Name);
                    Add(Effect.Effects, caller, name, at, repeats: !local);
                    break;
                case "dosync":
                    break;
                case "try":
                    foreach (var item in items) Attempted(item);
                    return;
                default:
                    if (mark is null) Add(Effect.Unknown, caller, name, at);
                    else if (mark != "pure") Add(Effect.Effects, caller, name, at, mark == "repeats");
                    break;
            }

            // The type of the value isn't known, so each :explicit conversion to the type may be the one.
            if (name == "cast" && !evaluator._conversions.IsEmpty && items is [Symbol made, ..])
                foreach (var own in evaluator._conversions.ExplicitTo(made.Name, KeyNamed(made, env)))
                    Converting(own, caller, at);
            foreach (var item in items) Code(item, env, locals, caller);

            // A part of try: a form of the body, or a catch or finally clause.
            void Attempted(SExprBase code)
            {
                if (code is not List { IsEmpty: false, First: Symbol { Name: "catch" or "finally" } clause } part)
                {
                    Code(code, env, locals, caller);
                    return;
                }

                // No limit on what an editor runs would end a finally that does not.
                if (clause.Name == "finally") Add(Effect.Unknown, caller, "finally", at);
                var within = new Locals(locals);
                var parts = part.Rest.ToArray();
                if (clause.Name == "catch" && parts.Length > 1) Bind(parts[1], within);
                foreach (var inner in parts.Skip(clause.Name == "catch" ? 2 : 0)) Code(inner, env, within, caller);
            }

            void Unquoted(SExprBase code)
            {
                if (code is List { IsEmpty: false, First: Symbol { Name: "unquote" or "unquote-splicing" } } unquote)
                    foreach (var item in unquote.Rest) Code(item, env, locals, caller);
                else if (code is List list)
                    foreach (var item in list) Unquoted(item);
                else if (code is VectorValue vector)
                    foreach (var item in vector.Items) Unquoted(item);
            }
        }

        // The code in a pattern: what each name of :or is when the value has none for it.
        private void Defaults(SExprBase pattern, Environment env, Locals locals, string caller)
        {
            var parts = pattern switch
            {
                List list => list,
                VectorValue vector => vector.Items,
                MapValue map => map.Items.SelectMany(e => new[] { e.Key, e.Value }),
                _ => []
            };
            if (pattern is MapValue shape)
                foreach (var (key, value) in shape.Items)
                    if (key is KeywordValue { Name: "or" } && value is MapValue fallbacks)
                        foreach (var fallback in fallbacks.Items.Values) Code(fallback, env, locals, caller);
            foreach (var part in parts) Defaults(part, env, locals, caller);
        }

        // Every name in a pattern, or in a parameter list.
        public static void Bind(SExprBase pattern, Locals names)
        {
            switch (pattern)
            {
                case Symbol symbol:
                    names.Bind(symbol.Name);
                    break;
                case List list:
                    foreach (var item in list) Bind(item, names);
                    break;
                case VectorValue vector:
                    foreach (var item in vector.Items) Bind(item, names);
                    break;
                case MapValue map:
                    // What :or gives is code that is run, not names that are bound.
                    foreach (var (key, value) in map.Items.Where(e => e.Key is not KeywordValue { Name: "or" }))
                    {
                        Bind(key, names);
                        Bind(value, names);
                    }

                    break;
            }
        }
    }

    private Effects EffectsOf(SExprBase value, string name, Environment env, DotNetDeclarations? declared = null,
        bool running = false)
    {
        var walk = new EffectWalk(this, declared ?? Declarations()) { Running = running };
        // What is not written in Lispish is known only by the name that the language has it by.
        var own = value switch
        {
            BuiltinFunction built => built.Name,
            GenericFunction => name,
            ClosureValue closure => closure.Name,
            _ => null
        };
        var library = own is not null && IsLibrarys(Unprefixed(own), value);
        var mark = library ? EffectTable.Of(Unprefixed(own!)) : null;
        if (value is ClosureValue written && mark is null)
        {
            walk.Asked(written, name);
            return walk.Found;
        }

        if (mark == "given") return new Effects([], ["f"]);
        if (library)
            walk.Code(new List([new Symbol(own!)]), _core, new(), own!);
        else if (value is BuiltinFunction { Tests: not null } or BuiltinFunction { Makes: not null }
                 || value is GenericFunction)
            walk.Code(new List([new Symbol(name)]), env, new(), name);
        else return new Effects([new Cause(Effect.Unknown, false, [], default)], []);
        // A built-in does it itself, with no call to name.
        return new Effects([.. walk.Found.Causes.Select(c => c with { Chain = [] })], []);
    }

    private void DefineEffects() => DefineBuiltin("%effect-of", (args, _) =>
    {
        var scope = _replScope ?? _global;
        if (args[0] is Symbol { Package: not null } dotNet)
        {
            var walk = new EffectWalk(this, Declarations());
            walk.Code(dotNet, scope, new(), dotNet.ToSyntax());
            return EffectData(new Effects([.. walk.Found.Causes.Select(c => c with { Chain = [] })], []));
        }

        var (name, value) = args[0] switch
        {
            Symbol symbol when TryLookupNamed(symbol.Name, scope, out var found) => (symbol.Name, found),
            Symbol symbol => throw new EvalException($"effect-of: {symbol.Name} is not defined", default)
            {
                Explain = _ => new Diagnostic("Unknown name")
                {
                    Primary = new Label(default, $"nothing is called {symbol.Name} here"),
                    Hint = $"Define {symbol.Name} before asking what it does, or check how it is spelled."
                }
            },
            List { IsEmpty: false, First: Symbol { Name: "fn" or "lambda" } } written => ("fn", Eval(written, scope)),
            var other => ("this", other)
        };
        if (value is not (ClosureValue or BuiltinFunction or GenericFunction))
            throw new EvalException($"effect-of: {name} is not a function", args[0].Position)
            {
                Explain = _ => new Diagnostic("Not a function")
                {
                    Primary = new Label(default, $"this is {Blame.Describe(value)}"),
                    Hint = "Ask of a function, as in (effect-of map)."
                }
            };
        return EffectData(EffectsOf(value, name, scope));
    }, signature: ["f"]);

    private SExprBase EffectData(Effects effects)
    {
        var because = effects.Causes.SelectMany(c => c.Chain).Distinct()
            .Select(c => (SExprBase)new List([new Symbol(c.Caller), new Symbol("calls"), new Symbol(c.Callee)]));
        return Entries(("effect", Word(effects.Effect.ToString())), ("because", new List([.. because])),
            ("of", new List([.. effects.Of.Select(n => new Symbol(n))])));
    }

    // The error of a function that declares itself pure and is not, or null.
    private EvalException? NotPure(ClosureValue closure, Effects effects)
    {
        if (effects.Causes.FirstOrDefault() is not { } cause) return null;
        var name = closure.Name ?? "the function";
        var message = $"{name}: declared pure, but calls {cause.Called}";
        var at = cause.At.IsKnown ? cause.At : closure.DefinedAt;
        return new EvalException(message, at)
        {
            Explain = _ => new Diagnostic("Not pure")
            {
                Primary = new Label(default, cause.Effect == Effect.Unknown
                    ? "what this does is not known"
                    : cause.Effect == Effect.Reads ? "this reads what can change" : "this has an effect"),
                Text = message,
                Hint = "Take the call out, or take pure out of the declare."
            }
        };
    }

    private void RequirePure(ClosureValue closure)
    {
        var walk = new EffectWalk(this, Declarations()) { SkipsUndefined = true };
        walk.Asked(closure, closure.Name ?? "the function");
        if (NotPure(closure, walk.Found) is { } broken) throw broken;
    }
}
