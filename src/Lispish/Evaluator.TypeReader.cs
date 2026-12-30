using System.Reflection.Emit;

namespace Lispish;

// Reads what was written in defclass, definterface and reify.
public sealed partial class Evaluator
{
    private sealed class TypeReader(Evaluator evaluator, Environment env, string what)
    {
        private readonly TypeSpec _spec = new();
        private readonly HashSet<string> _taken = [];
        private readonly HashSet<string> _methodNames = [];

        /// <summary>Names that only mean something inside the type, such as its own and its type parameters.</summary>
        public Dictionary<string, Type> Names { get; } = new();

        /// <summary>The <c>lambda</c> expressions that run the members, in the order members refer to them.</summary>
        public System.Collections.Generic.List<SExprBase> Functions { get; } = [];

        private EvalException Fail(string message, SExprBase at) => new($"{what}: {message}", at.Position);

        private EvalException Unknown(SExprBase member) => what == "reify" && member is Symbol type
            ? BareInterface(type)
            : what == "definterface" && member is List { Count: >= 4, First: Symbol { Name: "method" } } method
                && method[1] is Symbol name && BindingList.Items(method[2]) is { } parameters && method[3] is Symbol
                ? MethodInInterface(method, name, parameters)
                : Fail($"unknown member {member.ToSyntax()}", member);

        // A method as defclass has it, where an interface writes only its name, parameters and what it returns.
        private EvalException MethodInInterface(List method, Symbol name, List parameters)
        {
            var hasThis = parameters is { IsEmpty: false, First: Symbol { Name: "this" } };
            var withThis = hasThis ? parameters : new List([new Symbol("this"), .. parameters]);
            var signature = new List([name, withThis, .. method.Rest.Rest.Rest]);
            return new($"definterface: unknown member {method.ToSyntax()}", method.Position)
            {
                Explain = _ =>
                {
                    // Where this is missing too, the hint shows it, and there is no edit, as more than one thing is wrong.
                    var fix = hasThis
                        ? FixEdits.Rewrite(method.Position, method, signature, "Write it without method", Confidence.Likely)
                        : null;
                    return new Diagnostic("Unknown member")
                    {
                        Primary = new Label(default, "an interface's method is written without the word method"),
                        Hint = $"Write its name, parameters and return type, as in {signature.ToSyntax()}.",
                        Fixes = fix is null ? [] : [fix]
                    };
                }
            };
        }

        // (reify IThing (M (this) 1)), as Clojure has it.
        private EvalException BareInterface(Symbol written) =>
            new($"reify: unknown member {written.ToSyntax()}", written.Position)
            {
                Explain = _ => new Diagnostic("Unknown member")
                {
                    Primary = new Label(default, "an interface is named in an :implements clause"),
                    Hint = $"Put its members inside the clause, as in (reify (:implements {written.ToSyntax()} (Member [this] ...)))."
                }
            };

        // What someone from Common Lisp writes first.
        private EvalException SuperclassList(SExprBase written) => new($"{what}: unknown member ()", written.Position)
        {
            Explain = _ => new Diagnostic("Unknown member")
            {
                Primary = new Label(default, "defclass has no () member"),
                Hint = "A class has no list of superclasses. Leave it out, or write (:extends Type) to extend one."
            }
        };

        private EvalException GivenTwice(MemberSpec second, MemberSpec first) =>
            new($"{what}: duplicate member: {second.Name}", second.At)
            {
                Explain = _ => new Diagnostic("Member written twice")
                {
                    Primary = new Label(default, $"{second.Name} is declared again"),
                    Secondary = [new Label(first.At, "the first one")],
                    Hint = $"Keep one {second.Name}, or give them different parameters."
                }
            };

        // ---- the three forms

        public TypeSpec ReadClass(List members)
        {
            foreach (var member in members)
            {
                switch (member)
                {
                    case List { IsEmpty: true } empty when what == "defclass":
                        throw SuperclassList(empty);
                    case List { IsEmpty: false, First: KeywordValue { Name: "attributes" } } option:
                        _spec.Attributes.AddRange(evaluator.ReadAttributes(option, env));
                        break;
                    case List { Count: >= 2, First: KeywordValue { Name: "extends" } } clause:
                        if (_spec.Base is not null) throw Fail("a class extends one class", clause);
                        ReadClause(clause, extends: true, clause.Rest.Rest);
                        break;
                    case List { Count: >= 2, First: KeywordValue { Name: "implements" } } clause:
                        ReadClause(clause, extends: false, clause.Rest.Rest);
                        break;
                    case List { Count: 1, First: KeywordValue { Name: "closed" } } when what == "defclass":
                        _spec.Closed = true;
                        break;
                    case List { IsEmpty: false, First: KeywordValue { Name: "closed" } } clause:
                        throw Fail(what == "defclass" ? "a closed class is written (:closed)" : "only defclass can be closed", clause);
                    case List { IsEmpty: false, First: Symbol { Name: "property" } } property:
                        ReadProperty(property, null, inInterface: false);
                        break;
                    case List { IsEmpty: false, First: Symbol { Name: "event" } } declared:
                        ReadEvent(declared, null, inInterface: false);
                        break;
                    case List { IsEmpty: false, First: Symbol { Name: "field" } } field:
                        ReadField(field);
                        break;
                    case List { Count: >= 4, First: Symbol { Name: "method" } } method
                        when method[1] is Symbol { Package: null } name && BindingList.Of(method[2], what) is { } parameters
                            && method[3] is Symbol returns:
                        ClaimMethod(name);
                        _spec.Methods.Add(ReadMethod(name.Name, name, parameters, returns,
                            method.Rest.Rest.Rest.Rest, instance: true, typed: true));
                        break;
                    case List { Count: >= 5, First: Symbol { Name: "static" } }:
                        ReadStatic((List)member);
                        break;
                    case List { Count: >= 3, First: Symbol { Name: "constructor" } } constructor
                        when what != "reify" && BindingList.Of(constructor[1], what) is { } parameters:
                        ReadConstructor(constructor, parameters);
                        break;
                    default:
                        throw Unknown(member);
                }
            }

            return _spec;
        }

        public TypeSpec ReadInterface(List members)
        {
            foreach (var member in members)
            {
                switch (member)
                {
                    case List { IsEmpty: false, First: KeywordValue { Name: "attributes" } } option:
                        _spec.Attributes.AddRange(evaluator.ReadAttributes(option, env));
                        break;
                    case List { Count: >= 2, First: KeywordValue { Name: "extends" } } extends:
                        foreach (var written in extends.Rest) _spec.Interfaces.Add(InterfaceNamed(written));
                        break;
                    case List { IsEmpty: false, First: Symbol { Name: "property" } } property:
                        ReadProperty(property, null, inInterface: true);
                        break;
                    case List { IsEmpty: false, First: Symbol { Name: "event" } } declared:
                        ReadEvent(declared, null, inInterface: true);
                        break;
                    case List { IsEmpty: false, First: Symbol { Name: "field" } } field:
                        throw Fail("an interface cannot have a field", field);
                    case List { Count: >= 5, First: Symbol { Name: "static" } }:
                        ReadStatic((List)member);
                        break;
                    case List { Count: >= 3, First: Symbol { Package: null } head } method
                        when BindingList.Of(method[1], what) is { } parameters && method[2] is Symbol returns:
                        ReadSignature(head, parameters, returns, method.Rest.Rest.Rest);
                        break;
                    default:
                        throw Unknown(member);
                }
            }

            var seen = new Dictionary<string, MemberSpec>();
            foreach (var member in _spec.Methods)
            {
                var key = $"{member.Name}({string.Join(",", member.Parameters.Select(p => p.Type?.ToString()))})";
                if (!seen.TryAdd(key, member)) throw GivenTwice(member, seen[key]);
            }

            return _spec;
        }

        // ---- clauses

        public Type ClauseType(List clause)
        {
            var written = clause[1] is List { Count: 1 } wrapped ? wrapped[0] : clause[1];
            return TypeNamed(written);
        }

        private Type InterfaceNamed(SExprBase written)
        {
            var type = TypeNamed(written);
            return type.IsInterface ? type : throw Fail($"{DotNet.NameOf(type)} is not an interface", written);
        }

        private void ReadClause(List clause, bool extends, List members)
        {
            var type = ClauseType(clause);
            if (extends)
            {
                if (type.IsInterface || type.IsSealed || type.IsValueType)
                    throw Fail(
                        $"{DotNet.NameOf(type)} is {(type.IsInterface ? "an interface" : "sealed")}, "
                        + "so it cannot be extended", clause[1]);
                _spec.Base = type;
            }
            else
            {
                if (!type.IsInterface) throw Fail($"{DotNet.NameOf(type)} is not an interface", clause[1]);
                _spec.Interfaces.Add(type);
            }

            foreach (var member in members)
            {
                switch (member)
                {
                    // Only reify has arguments for the base constructor here, and reads them itself.
                    case List { IsEmpty: false, First: KeywordValue { Name: "args" } } when extends && what == "reify":
                        break;
                    case List { IsEmpty: false, First: Symbol { Name: "property" } } property:
                        ReadProperty(property, type, inInterface: false);
                        break;
                    case List { IsEmpty: false, First: Symbol { Name: "event" } } declared:
                        ReadEvent(declared, type, inInterface: false);
                        break;
                    case List { Count: >= 4, First: Symbol { Name: "method" } } method
                        when method[1] is Symbol { Package: null } name && BindingList.Of(method[2], what) is { } parameters
                            && method[3] is Symbol returns:
                        _spec.Methods.Add(ReadMethod(name.Name, name, parameters, returns,
                            method.Rest.Rest.Rest.Rest, instance: true, typed: true) with { Clause = type });
                        break;
                    case List { Count: >= 2, First: Symbol { Package: null } head } method
                        when BindingList.Of(method[1], what) is { } parameters:
                        var (bare, _) = SplitTypeParameters(head);
                        _spec.Methods.Add(ReadMethod(bare, head, parameters, null, method.Rest.Rest,
                            instance: true, typed: false) with { Clause = type });
                        break;
                    default:
                        throw Unknown(member);
                }
            }
        }

        // ---- members

        private void Claim(string member, SExprBase at)
        {
            if (!_taken.Add(member) || _methodNames.Contains(member)) throw Fail($"duplicate member: {member}", at);
            RequireIdentifier(member, at as Symbol ?? new Symbol(member) { Position = at.Position }, what);
        }

        // Methods can be overloaded, so only clash with other kinds of member.
        private void ClaimMethod(Symbol name)
        {
            if (_taken.Contains(name.Name)) throw Fail($"duplicate member: {name.Name}", name);
            _methodNames.Add(name.Name);
            RequireIdentifier(name.Name, name, what);
        }

        private void ReadStatic(List member)
        {
            if (member[1] is not Symbol { Package: null } name || BindingList.Of(member[2], what) is not { } parameters
                || member[3] is not Symbol returns || what == "reify")
                throw Unknown(member);

            Claim(name.Name, name);
            _spec.Statics.Add(ReadMethod(name.Name, name, parameters, returns, member.Rest.Rest.Rest.Rest,
                instance: false, typed: true));
        }

        private static (string Name, string[] TypeParameters) SplitTypeParameters(Symbol written) =>
            TypeNames.TrySplitGeneric(written.Name, out _, out var arguments)
                ? (written.Name[..written.Name.IndexOf('<')], arguments.ToArray())
                : (written.Name, []);

        // (Name (this (parameter Type)...) ReturnType [(:attributes ...)] body...) in an interface.
        private void ReadSignature(Symbol head, List parameters, Symbol returns, List rest)
        {
            var (name, typeParameters) = SplitTypeParameters(head);
            ClaimMethod(new Symbol(name) { Position = head.Position });
            var hidden = new Dictionary<string, Type?>();
            for (var i = 0; i < typeParameters.Length; i++)
            {
                hidden[typeParameters[i]] = Names.GetValueOrDefault(typeParameters[i]);
                Names[typeParameters[i]] = Type.MakeGenericMethodParameter(i);
            }

            _spec.Methods.Add(ReadMethod(name, head, parameters, returns, rest, instance: true, typed: true,
                optionalBody: true) with { TypeParameters = typeParameters });

            foreach (var (parameter, before) in hidden)
                if (before is null) Names.Remove(parameter);
                else Names[parameter] = before;
        }

        private MemberSpec ReadMethod(string name, Symbol at, List parameters, Symbol? returns, List rest,
            bool instance, bool typed, bool optionalBody = false)
        {
            var (self, read) = ReadParameters(at, parameters, instance, typed);
            var (attributes, body) = ReadBodyAttributes(rest, optionalBody);
            if (body.IsEmpty && !optionalBody) throw Fail($"{at.Name} has no body", at);

            var returned = returns is null ? null : TypeNamed(returns);
            if (!body.IsEmpty) RequireBoxable(at, [returned, ..read.Select(p => p.Type)]);
            return new MemberSpec(name, read, returned, attributes,
                body.IsEmpty ? -1 : Function(self, read, body, at.Position), at.Position);
        }

        // A function is given and returns objects, which a ref struct or a pointer cannot be.
        private void RequireBoxable(Symbol at, IEnumerable<Type?> types)
        {
            foreach (var type in types)
                if (type is { IsPointer: true } || type is not null && !DotNet.IsBeingMade(type) && type.IsByRefLike)
                    throw Fail($"{DotNet.NameOf(type)} is a ref struct or pointer, which a member cannot take or return", at);
        }

        // (:attributes ...) before a body, unless it is all there is and so is the body.
        private (IReadOnlyList<CustomAttributeBuilder>, List) ReadBodyAttributes(List rest, bool optionalBody) =>
            !rest.IsEmpty && rest.First is List { IsEmpty: false, First: KeywordValue { Name: "attributes" } } option
                && (optionalBody || !rest.Rest.IsEmpty)
                ? (evaluator.ReadAttributes(option, env), rest.Rest)
                : ([], rest);

        // The parameter for the object itself, if it is wanted, and the others.
        private (Symbol? Self, System.Collections.Generic.List<ParameterSpec>) ReadParameters(
            Symbol member, List parameters, bool instance, bool typed)
        {
            Symbol? self = null;
            var rest = parameters.ToArray().AsEnumerable();
            if (instance)
            {
                self = parameters.IsEmpty ? null : parameters.First as Symbol;
                if (self is null or { Name: "&" })
                    throw Fail($"{member.Name} needs a parameter for the object itself", member);
                rest = rest.Skip(1);
            }

            var read = rest.Select(p => ReadParameter(p, typed)).ToList();
            var names = read.Select(p => p.Name).ToList();
            if (self is not null) names.Add(self.Name);
            if (names.Distinct().Count() != names.Count) throw Fail($"{member.Name} has a parameter twice", member);
            return (self, read);
        }

        // Name, (Name Type) or (Name Type (:attributes ...)); where the type is known already it can be left out.
        private ParameterSpec ReadParameter(SExprBase written, bool typed)
        {
            var usage = $"a parameter is (name Type), got {written.ToSyntax()}";
            if (written is Symbol { Package: null } bare && !typed && bare.Name != "&")
                return new ParameterSpec(bare.Name, null, []);
            if (written is not List { Count: >= 2 and <= 3, First: Symbol { Package: null } name } pair)
                throw Fail(usage, written);
            RequireIdentifier(name.Name, name, what);

            if (pair.Count == 2 && !typed && pair[1] is List option)
                return new ParameterSpec(name.Name, null, evaluator.ReadAttributes(option, env));
            if (pair[1] is not Symbol type) throw Fail(usage, written);
            return new ParameterSpec(name.Name, TypeNamed(type),
                pair.Count == 3 ? evaluator.ReadAttributes(pair[2], env) : []);
        }

        private int Function(Symbol? self, IEnumerable<ParameterSpec> parameters, List body, SourcePosition at)
        {
            var names = parameters.Select(p => (SExprBase)new Symbol(p.Name));
            if (self is not null) names = names.Prepend(new Symbol(self.Name));
            // One that awaits is an async function, which only a method that returns a task can have.
            var awaits = body.Any(e => e is List code && evaluator.MentionsAwaitExpanded(code, env, orUsing: false));
            Functions.Add(GeneratedCode.Function(awaits, names, body) with { Position = at });
            return Functions.Count - 1;
        }

        // (field Name Type [:static]) is a public field, which is read and set as a property is.
        private void ReadField(List form)
        {
            if (what == "reify") throw Fail("an object cannot declare a field; use defclass", form);

            var usage = $"a field is (field Name Type) or (field Name Type :static), got {form.ToSyntax()}";
            if (form.Count is < 3 or > 4 || form[1] is not Symbol { Package: null } name || form[2] is not Symbol written
                || form.Count == 4 && form[3] is not KeywordValue { Name: "static" })
                throw Fail(usage, form);

            Claim(name.Name, name);
            _spec.Fields.Add(new FieldSpec(name.Name, TypeNamed(written), form.Count == 4, form.Position));
        }

        // ---- properties and events

        // (property Name [Type] [(:attributes ...)] accessor...)
        private void ReadProperty(List form, Type? clause, bool inInterface)
        {
            var (name, type, attributes, accessors) = ReadHeading(form, clause);
            var made = new System.Collections.Generic.List<MemberSpec>();

            MemberSpec Accessor(string kind, Symbol? self,
                System.Collections.Generic.List<ParameterSpec> indexes, List body, SExprBase at)
            {
                var get = kind == "get";
                var parameters = get ? indexes : indexes.Append(new ParameterSpec("value", type, [])).ToList();
                return new MemberSpec($"{(get ? "get" : "set")}_{name.Name}", parameters,
                    get ? type : typeof(void), [], body.IsEmpty ? -1 : 0, at.Position)
                {
                    Clause = clause, IsAccessor = true, IsInit = kind == "init"
                };
            }

            foreach (var accessor in accessors)
            {
                switch (accessor)
                {
                    case Symbol { Name: "get" or "set" or "init" } kind when inInterface:
                        made.Add(Accessor(kind.Name, null, [], List.Empty, kind));
                        break;
                    case List { Count: >= 2, First: Symbol { Name: "get" or "set" or "init" } kind } written
                        when BindingList.Of(written[1], what) is { } parameters:
                    {
                        var (self, read) = ReadParameters(kind, parameters, instance: true, typed: false);
                        var value = kind.Name == "get" ? null : read.LastOrDefault()
                            ?? throw Fail($"{kind.Name} needs a parameter for the value", written);
                        var indexes = value is null ? read : read.SkipLast(1).ToList();
                        var body = written.Rest.Rest;
                        if (body.IsEmpty && !inInterface) throw Fail($"{kind.Name} has no body", written);

                        var spec = Accessor(kind.Name, self, indexes, body, written);
                        if (value is not null) spec = spec with { Parameters = [..indexes, value with { Type = type }] };
                        if (!body.IsEmpty)
                        {
                            RequireBoxable(kind, [type, ..read.Select(p => p.Type)]);
                            spec = spec with { Function = Function(self, read, body, written.Position) };
                        }

                        made.Add(spec);
                        break;
                    }
                    default:
                        throw Unknown(accessor);
                }
            }

            if (made.Count == 0)
            {
                made.Add(Accessor("get", null, [], List.Empty, form));
                made.Add(Accessor("set", null, [], List.Empty, form));
            }

            if (made.Select(a => a.Name).Distinct().Count() != made.Count)
                throw Fail($"{name.Name} has an accessor twice", form);
            if (clause is null && type is null) throw Fail($"{name.Name} needs a type", form);
            _spec.Properties.Add(new PropertySpec(name.Name, type, attributes)
            {
                Clause = clause, Accessors = made, At = form.Position
            });
        }

        // (event Name [Type] [(:attributes ...)] accessor...)
        private void ReadEvent(List form, Type? clause, bool inInterface)
        {
            var (name, type, attributes, accessors) = ReadHeading(form, clause);
            if (type is not null && !typeof(Delegate).IsAssignableFrom(type) && !DotNet.IsBeingMade(type))
                throw Fail($"{DotNet.NameOf(type)} is not a type of delegate", form);
            if (clause is null && type is null) throw Fail($"{name.Name} needs a type", form);

            MemberSpec Accessor(string kind, int function, string handler, SExprBase at) =>
                new($"{kind}_{name.Name}", [new ParameterSpec(handler, type, [])], typeof(void), [], function,
                    at.Position) { Clause = clause, IsAccessor = true };

            var made = new System.Collections.Generic.List<MemberSpec>();
            foreach (var accessor in accessors)
            {
                if (accessor is not List { Count: >= 3, First: Symbol { Name: "add" or "remove" } kind } written
                    || BindingList.Of(written[1], what) is not { } parameters || inInterface)
                    throw Unknown(accessor);

                var (self, read) = ReadParameters(kind, parameters, instance: true, typed: false);
                if (read.Count != 1) throw Fail($"{kind.Name} needs a parameter for the handler", written);
                made.Add(Accessor(kind.Name, Function(self, read, written.Rest.Rest, written.Position),
                    read[0].Name, written));
            }

            if (made.Count == 0) made = [Accessor("add", -1, "handler", form), Accessor("remove", -1, "handler", form)];
            else if (made.Select(a => a.Name).Distinct().Count() != 2)
                throw Fail($"{name.Name} needs both add and remove", form);
            _spec.Events.Add(new PropertySpec(name.Name, type, attributes)
            {
                Clause = clause, Accessors = made, At = form.Position
            });
        }

        // The name, type and attributes that a property or event starts with, and what follows them.
        private (Symbol, Type?, IReadOnlyList<CustomAttributeBuilder>, List) ReadHeading(List form, Type? clause)
        {
            if (form.Count < 2 || form[1] is not Symbol { Package: null } name) throw Unknown(form);
            if (clause is null) Claim(name.Name, name);

            var rest = form.Rest.Rest;
            Type? type = null;
            if (!rest.IsEmpty && rest.First is Symbol { Name: not ("get" or "set" or "init") } written)
            {
                type = TypeNamed(written);
                rest = rest.Rest;
            }

            IReadOnlyList<CustomAttributeBuilder> attributes = [];
            if (!rest.IsEmpty && rest.First is List { IsEmpty: false, First: KeywordValue } option)
            {
                attributes = evaluator.ReadAttributes(option, env);
                rest = rest.Rest;
            }

            return (name, type, attributes, rest);
        }

        // ---- constructors

        // (constructor (this (name Type)...) [(:attributes ...)] [(:base argument...)] body...)
        private void ReadConstructor(List form, List parameters)
        {
            var at = (Symbol)form[0];
            var (self, read) = ReadParameters(at, parameters, instance: true, typed: true);
            var (attributes, body) = ReadBodyAttributes(form.Rest.Rest, optionalBody: true);
            RequireBoxable(at, read.Select(p => p.Type));

            var baseFunction = -1;
            SExprBase[] arguments = [];
            if (!body.IsEmpty && body.First is List { IsEmpty: false, First: KeywordValue { Name: "base" } } call)
            {
                var given = call.Rest.ToArray();
                arguments = given;
                baseFunction = Function(null, read,
                    new List([new List([new Symbol("quasiquote"), new List(given.Select(a =>
                        (SExprBase)new List([new Symbol("unquote"), a])).ToArray())])]), at.Position);
                body = body.Rest;
            }

            _spec.Constructors.Add(new ConstructorSpec(read, attributes, baseFunction, arguments,
                body.IsEmpty ? -1 : Function(self, read, body, at.Position), form.Position));
        }

        // ---- types

        public Type TypeNamed(SExprBase written)
        {
            if (written is not Symbol { Package: null } symbol)
                throw Fail($"expected a type, got {written.ToSyntax()}", written);

            var expanded = ExpandTypeName(symbol, env, Names.Keys);
            return Names.GetValueOrDefault(symbol.Name)
                // The names that parameters are typed with, unless the program imports another type by one of them.
                ?? (expanded == symbol.Name ? NamedByLispish(symbol.Name) : null)
                ?? Resolve(expanded)
                ?? evaluator.RecordClass(symbol.Name, env)
                ?? throw Fail($"unknown type {symbol.Name}", symbol);
        }

        private static Type? NamedByLispish(string name) => name.StartsWith("lispish/", StringComparison.Ordinal)
            ? NamedByLispish(name["lispish/".Length..])
            : name switch
            {
                "Integer" or "Int64" => typeof(long),
                "Byte" => typeof(byte),
                "Int16" => typeof(short),
                "Int32" => typeof(int),
                "BigInteger" => typeof(System.Numerics.BigInteger),
                "Single" => typeof(float),
                "Double" => typeof(double),
                "Decimal" => typeof(decimal),
                "String" => typeof(string),
                "Char" => typeof(char),
                "Boolean" => typeof(bool),
                "Guid" => typeof(Guid),
                "DateTime" => typeof(DateTime),
                "Any" or "Object" => typeof(object),
                "Nothing" => typeof(void),
                _ => null
            };

        // A generic type can be given the names that only mean something here.
        private Type? Resolve(string name)
        {
            if (Names.TryGetValue(name, out var local)) return local;
            if (DotNet.TryFindType(name, out var type)) return type;
            if (!TypeNames.TrySplitGeneric(name, out var definition, out var arguments)
                || !DotNet.TryFindType(definition, out var open)) return null;

            var found = arguments.Select(Resolve).ToArray();
            return found.Contains(null) ? null : open.MakeGenericType(found!);
        }
    }
}
